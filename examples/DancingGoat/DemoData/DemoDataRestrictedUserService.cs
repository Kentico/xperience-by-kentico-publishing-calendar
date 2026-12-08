using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CMS.Base;
using CMS.ContentEngine;
using CMS.ContentWorkflowEngine;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;
using CMS.Websites;
using CMS.Workspaces;

using Kentico.Membership;
using Kentico.Xperience.Admin.Base.UIPages;
using Kentico.Xperience.Admin.Websites.UIPages;

namespace DancingGoat.DemoData;

/// <summary>
/// Creates (or resets) a non-administrator role and user for the publishing calendar permission e2e tests:
/// the calendar application, the website channel with <c>View</c> only (pages need page permissions), page
/// permissions <c>Display</c> + <c>Read</c> on the channel root, Content hub <c>View</c> in two workspaces, no email
/// channel. One page breaks permission inheritance and denies the role, so it is hidden. The role works in the
/// "Ready for review" step of the Article review workflow; page <c>Update</c> on the channel root is off until
/// <see cref="SetPageUpdate"/> turns it on ("Waiting on my review" needs both).
/// Runtime state only: Continuous Integration serialization is suspended, so <c>App_Data/CIRepository</c> does not change.
/// </summary>
public sealed class DemoDataRestrictedUserService
{
    public const string USER_NAME = "calendar-restricted";

    /// <summary>Local development only; the same as the committed administrator password.</summary>
    public const string PASSWORD = "Pass@12345";

    public const string ROLE_NAME = "PublishingCalendar.E2ERestricted";

    /// <summary>The calendar's application identifier (<c>PublishingCalendarApplicationPage.IDENTIFIER</c>, internal to the library).</summary>
    private const string CALENDAR_APPLICATION = "publishing-calendar-app";

    /// <summary>Workspaces with Content hub <c>View</c>: two of four, so the calendar lists them under the content hub option.</summary>
    private static readonly string[] visibleWorkspaces = ["DancingGoat.DancingGoatEvents", "DancingGoat.DancingGoatLtd"];

    /// <summary>Workflow step the role works in (step role), for "Waiting on my review".</summary>
    private const string REVIEW_WORKFLOW_NAME = "DancingGoat.ArticleReview";
    private const string REVIEW_STEP_NAME = "DancingGoat.ReadyForReview";

    private const string ADMINISTRATOR_USER_NAME = "administrator";

    /// <summary>Role description prefix that records the denied page, so the next run restores its inheritance first.</summary>
    private const string DENIED_PAGE_MARKER = "Denied page: ";

    private static readonly SemaphoreSlim fixtureLock = new(1, 1);

    private readonly IInfoProvider<RoleInfo> roleProvider;
    private readonly IInfoProvider<UserInfo> userProvider;
    private readonly IInfoProvider<UserRoleInfo> userRoleProvider;
    private readonly IInfoProvider<ApplicationPermissionInfo> applicationPermissionProvider;
    private readonly IInfoProvider<WorkspaceDataPermissionInfo> workspacePermissionProvider;
    private readonly IInfoProvider<WorkspaceInfo> workspaceProvider;
    private readonly IInfoProvider<WebsiteChannelInfo> websiteChannelProvider;
    private readonly IInfoProvider<ChannelInfo> channelProvider;
    private readonly IWebPageAclManagerFactory webPageAclManagerFactory;
    private readonly IInfoProvider<ContentWorkflowInfo> workflowProvider;
    private readonly IInfoProvider<ContentWorkflowStepInfo> workflowStepProvider;
    private readonly IInfoProvider<ContentWorkflowStepRoleInfo> workflowStepRoleProvider;
    private readonly AdminUserManager userManager;


    public DemoDataRestrictedUserService(
        IInfoProvider<RoleInfo> roleProvider,
        IInfoProvider<UserInfo> userProvider,
        IInfoProvider<UserRoleInfo> userRoleProvider,
        IInfoProvider<ApplicationPermissionInfo> applicationPermissionProvider,
        IInfoProvider<WorkspaceDataPermissionInfo> workspacePermissionProvider,
        IInfoProvider<WorkspaceInfo> workspaceProvider,
        IInfoProvider<WebsiteChannelInfo> websiteChannelProvider,
        IInfoProvider<ChannelInfo> channelProvider,
        IWebPageAclManagerFactory webPageAclManagerFactory,
        IInfoProvider<ContentWorkflowInfo> workflowProvider,
        IInfoProvider<ContentWorkflowStepInfo> workflowStepProvider,
        IInfoProvider<ContentWorkflowStepRoleInfo> workflowStepRoleProvider,
        AdminUserManager userManager)
    {
        this.roleProvider = roleProvider;
        this.userProvider = userProvider;
        this.userRoleProvider = userRoleProvider;
        this.applicationPermissionProvider = applicationPermissionProvider;
        this.workspacePermissionProvider = workspacePermissionProvider;
        this.workspaceProvider = workspaceProvider;
        this.websiteChannelProvider = websiteChannelProvider;
        this.channelProvider = channelProvider;
        this.webPageAclManagerFactory = webPageAclManagerFactory;
        this.workflowProvider = workflowProvider;
        this.workflowStepProvider = workflowStepProvider;
        this.workflowStepRoleProvider = workflowStepRoleProvider;
        this.userManager = userManager;
    }


    /// <summary>
    /// Sets up the role, user, and permissions. Run after the demo data refresh: the denied page is the most recently
    /// changed leaf page that is not published, so it shows in the calendar around today (and is not hidden by paging).
    /// </summary>
    public async Task<DemoDataRestrictedUserSummary> Setup(CancellationToken cancellationToken)
    {
        await fixtureLock.WaitAsync(cancellationToken);
        try
        {
            var websiteChannel = (await websiteChannelProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).Single();
            var channels = (await channelProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).ToList();
            var workspaces = (await workspaceProvider.Get()
                .WhereIn(nameof(WorkspaceInfo.WorkspaceName), visibleWorkspaces)
                .OrderBy(nameof(WorkspaceInfo.WorkspaceDisplayName))
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).ToList();
            if (workspaces.Count != visibleWorkspaces.Length)
            {
                throw new InvalidOperationException($"Workspaces not found: {string.Join(", ", visibleWorkspaces)}.");
            }

            // Only users with administration access may edit one; act as the administrator
            var administrator = (await userProvider.Get()
                .WhereEquals(nameof(UserInfo.UserName), ADMINISTRATOR_USER_NAME)
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).Single();

            // The user provider checks the request's authenticated user (anonymous here)
            MembershipContext.AuthenticatedUser = administrator;

            DemoDataRestrictedUserSummary summary;
            using (new CMSActionContext(administrator) { ContinuousIntegrationAllowObjectSerialization = false, SendEmails = false })
            {
                var role = await EnsureRole(cancellationToken);
                int userId = await EnsureUser(role, cancellationToken);
                await SetApplicationPermissions(role, websiteChannel, cancellationToken);
                await SetWorkspacePermissions(role, workspaces, cancellationToken);
                var page = await SetPagePermissions(role, websiteChannel, cancellationToken);
                var reviewStep = await SetWorkflowStepRole(role, cancellationToken);

                summary = new DemoDataRestrictedUserSummary
                {
                    UserName = USER_NAME,
                    UserId = userId,
                    RoleName = ROLE_NAME,
                    WebsiteChannelId = websiteChannel.WebsiteChannelChannelID,
                    HiddenChannelIds = channels.Where(c => c.ChannelID != websiteChannel.WebsiteChannelChannelID).Select(c => c.ChannelID).ToArray(),
                    VisibleWorkspaceIds = workspaces.Select(w => w.WorkspaceID).ToArray(),
                    VisibleWorkspaceNames = workspaces.Select(w => w.WorkspaceDisplayName).ToArray(),
                    DeniedPageTitle = page.Title,
                    ReviewStepId = reviewStep.ContentWorkflowStepID,
                    ReviewStepName = reviewStep.ContentWorkflowStepDisplayName,
                };
            }

            // Kentico caches role and page permissions (dependencies on cms.role, cms.applicationpermission, ...)
            CacheHelper.ClearCache();

            return summary;
        }
        finally
        {
            fixtureLock.Release();
        }
    }


    /// <summary>
    /// Grants (or takes away) the role page <c>Update</c> on the channel root, next to <c>Display</c> + <c>Read</c>.
    /// Pages that inherit get it; the denied page keeps no permissions.
    /// </summary>
    public async Task SetPageUpdate(bool enabled, CancellationToken cancellationToken)
    {
        await fixtureLock.WaitAsync(cancellationToken);
        try
        {
            var role = (await roleProvider.Get()
                .WhereEquals(nameof(RoleInfo.RoleName), ROLE_NAME)
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault()
                ?? throw new InvalidOperationException($"Role {ROLE_NAME} not found. Create the restricted user first.");
            var websiteChannel = (await websiteChannelProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).Single();
            var administrator = (await userProvider.Get()
                .WhereEquals(nameof(UserInfo.UserName), ADMINISTRATOR_USER_NAME)
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).Single();
            MembershipContext.AuthenticatedUser = administrator;

            using (new CMSActionContext(administrator) { ContinuousIntegrationAllowObjectSerialization = false, SendEmails = false })
            {
                await SetRootPagePermissions(role, webPageAclManagerFactory.Create(websiteChannel.WebsiteChannelID), enabled, cancellationToken);
            }

            CacheHelper.ClearCache();
        }
        finally
        {
            fixtureLock.Release();
        }
    }


    /// <summary>Root page permissions of the role: <c>Display</c> + <c>Read</c>, plus <c>Update</c> when <paramref name="update"/>.</summary>
    private static async Task SetRootPagePermissions(RoleInfo role, IWebPageAclManager aclManager, bool update, CancellationToken cancellationToken)
    {
        var root = await aclManager.GetPermissions(0, cancellationToken);
        var rootRoles = root.PermissionsConfiguration.Roles.Where(r => r.RoleID != role.RoleID).ToList();
        string[] permissions = update
            ? [WebPageAclPermissions.DISPLAY, WebPageAclPermissions.READ, WebPageAclPermissions.UPDATE]
            : [WebPageAclPermissions.DISPLAY, WebPageAclPermissions.READ];
        rootRoles.Add(new WebPageAclRole { RoleID = role.RoleID, Permissions = permissions });
        await aclManager.SetPermissions(0, new WebPageAclConfiguration { Roles = rootRoles }, cancellationToken);
    }


    /// <summary>The role works in the review step only (step role binding; no full control).</summary>
    private async Task<ContentWorkflowStepInfo> SetWorkflowStepRole(RoleInfo role, CancellationToken cancellationToken)
    {
        var workflow = (await workflowProvider.Get()
            .WhereEquals(nameof(ContentWorkflowInfo.ContentWorkflowName), REVIEW_WORKFLOW_NAME)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).SingleOrDefault()
            ?? throw new InvalidOperationException($"Workflow {REVIEW_WORKFLOW_NAME} not found.");
        var step = (await workflowStepProvider.Get()
            .WhereEquals(nameof(ContentWorkflowStepInfo.ContentWorkflowStepWorkflowID), workflow.ContentWorkflowID)
            .WhereEquals(nameof(ContentWorkflowStepInfo.ContentWorkflowStepName), REVIEW_STEP_NAME)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).SingleOrDefault()
            ?? throw new InvalidOperationException($"Workflow step {REVIEW_STEP_NAME} not found.");

        var existing = await workflowStepRoleProvider.Get()
            .WhereEquals(nameof(ContentWorkflowStepRoleInfo.ContentWorkflowStepRoleRoleID), role.RoleID)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        foreach (var binding in existing.Where(b => b.ContentWorkflowStepRoleContentWorkflowStepID != step.ContentWorkflowStepID))
        {
            workflowStepRoleProvider.Delete(binding);
        }
        if (!existing.Any(b => b.ContentWorkflowStepRoleContentWorkflowStepID == step.ContentWorkflowStepID))
        {
            workflowStepRoleProvider.Set(new ContentWorkflowStepRoleInfo
            {
                ContentWorkflowStepRoleContentWorkflowStepID = step.ContentWorkflowStepID,
                ContentWorkflowStepRoleRoleID = role.RoleID,
            });
        }

        return step;
    }


    private async Task<RoleInfo> EnsureRole(CancellationToken cancellationToken)
    {
        var role = (await roleProvider.Get()
            .WhereEquals(nameof(RoleInfo.RoleName), ROLE_NAME)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
        if (role is null)
        {
            role = new RoleInfo
            {
                RoleName = ROLE_NAME,
                RoleDisplayName = "Publishing calendar e2e (restricted)",
                RoleDescription = "",
            };
            roleProvider.Set(role);
        }

        return role;
    }


    private async Task<int> EnsureUser(RoleInfo role, CancellationToken cancellationToken)
    {
        var user = (await userProvider.Get()
            .WhereEquals(nameof(UserInfo.UserName), USER_NAME)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
        if (user is null)
        {
            user = new UserInfo
            {
                UserName = USER_NAME,
                Email = $"{USER_NAME}@localhost.local",
                FirstName = "Calendar",
                LastName = "Restricted",
                UserEnabled = true,
                UserAdministrationAccess = true,
                UserIsExternal = false,
                UserIsPendingRegistration = false,
            };
            userProvider.Set(user);
        }

        // Xperience adds a first password only to users with pending registration
        if (string.IsNullOrEmpty(user.GetValue("UserPassword") as string))
        {
            user.UserIsPendingRegistration = true;
            userProvider.Set(user);
        }

        var applicationUser = await userManager.FindByIdAsync(user.UserID.ToString());
        var result = await userManager.HasPasswordAsync(applicationUser)
            ? await userManager.ResetPasswordAsync(applicationUser, await userManager.GeneratePasswordResetTokenAsync(applicationUser), PASSWORD)
            : await userManager.AddPasswordAsync(applicationUser, PASSWORD);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        user = await userProvider.GetAsync(user.UserID, cancellationToken);
        if (user.UserIsPendingRegistration || !user.UserEnabled)
        {
            user.UserIsPendingRegistration = false;
            user.UserEnabled = true;
            userProvider.Set(user);
        }

        var roles = await userRoleProvider.Get()
            .WhereEquals(nameof(UserRoleInfo.UserID), user.UserID)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        foreach (var other in roles.Where(r => r.RoleID != role.RoleID))
        {
            userRoleProvider.Delete(other);
        }
        if (!roles.Any(r => r.RoleID == role.RoleID))
        {
            userRoleProvider.Set(new UserRoleInfo { UserID = user.UserID, RoleID = role.RoleID });
        }

        return user.UserID;
    }


    private async Task SetApplicationPermissions(RoleInfo role, WebsiteChannelInfo websiteChannel, CancellationToken cancellationToken)
    {
        var existing = await applicationPermissionProvider.Get()
            .WhereEquals(nameof(ApplicationPermissionInfo.RoleID), role.RoleID)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        foreach (var permission in existing)
        {
            applicationPermissionProvider.Delete(permission);
        }

        // Channel application name: prefix + "_" + channel GUID (what Role management stores)
        string websiteApplication = $"{WebPagesApplication.IDENTIFIER}_{websiteChannel.WebsiteChannelGUID}";
        foreach (string application in new[] { CALENDAR_APPLICATION, websiteApplication })
        {
            applicationPermissionProvider.Set(new ApplicationPermissionInfo
            {
                RoleID = role.RoleID,
                ApplicationName = application,
                PermissionName = SystemPermissions.VIEW,
            });
        }
    }


    private async Task SetWorkspacePermissions(RoleInfo role, IEnumerable<WorkspaceInfo> workspaces, CancellationToken cancellationToken)
    {
        var existing = await workspacePermissionProvider.Get()
            .WhereEquals(nameof(WorkspaceDataPermissionInfo.WorkspaceDataPermissionRoleID), role.RoleID)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        foreach (var permission in existing)
        {
            workspacePermissionProvider.Delete(permission);
        }

        foreach (var workspace in workspaces)
        {
            workspacePermissionProvider.Set(new WorkspaceDataPermissionInfo
            {
                WorkspaceDataPermissionRoleID = role.RoleID,
                WorkspaceDataPermissionWorkspaceID = workspace.WorkspaceID,
                WorkspaceDataPermissionApplicationName = ContentHubApplication.IDENTIFIER,
                WorkspaceDataPermissionPermissionName = SystemPermissions.VIEW,
            });
        }
    }


    private async Task<(int WebPageItemId, string Title)> SetPagePermissions(RoleInfo role, WebsiteChannelInfo websiteChannel, CancellationToken cancellationToken)
    {
        var aclManager = webPageAclManagerFactory.Create(websiteChannel.WebsiteChannelID);

        // Root: the role can see and read every page that inherits; Update stays off until SetPageUpdate
        await SetRootPagePermissions(role, aclManager, false, cancellationToken);

        // The page denied by the previous run inherits again
        string description = role.RoleDescription ?? "";
        if (description.StartsWith(DENIED_PAGE_MARKER, StringComparison.Ordinal)
            && int.TryParse(description[DENIED_PAGE_MARKER.Length..], out int previousPageId))
        {
            try
            {
                await aclManager.RestoreInheritance(previousPageId, cancellationToken);
            }
            catch (InvalidOperationException)
            {
                // Page no longer exists
            }
        }

        var page = await FindDeniedPage(websiteChannel.WebsiteChannelID, cancellationToken);

        await aclManager.BreakInheritance(page.WebPageItemId, cancellationToken);
        var pageAcl = await aclManager.GetPermissions(page.WebPageItemId, cancellationToken);
        await aclManager.SetPermissions(page.WebPageItemId, new WebPageAclConfiguration
        {
            Roles = pageAcl.PermissionsConfiguration.Roles.Where(r => r.RoleID != role.RoleID).ToList(),
        }, cancellationToken);

        role.RoleDescription = $"{DENIED_PAGE_MARKER}{page.WebPageItemId}";
        roleProvider.Set(role);

        return page;
    }


    /// <summary>Most recently changed leaf page that is not published and not scheduled.</summary>
    private static async Task<(int WebPageItemId, string Title)> FindDeniedPage(int websiteChannelId, CancellationToken cancellationToken)
    {
        const string query = """
            SELECT TOP 1 wpi.WebPageItemID, lm.ContentItemLanguageMetadataDisplayName
            FROM CMS_WebPageItem wpi
            INNER JOIN CMS_ContentItemLanguageMetadata lm
                ON lm.ContentItemLanguageMetadataContentItemID = wpi.WebPageItemContentItemID
            WHERE wpi.WebPageItemWebsiteChannelID = @WebsiteChannelID
                AND NOT EXISTS (SELECT 1 FROM CMS_WebPageItem child WHERE child.WebPageItemParentID = wpi.WebPageItemID)
                AND lm.ContentItemLanguageMetadataLatestVersionStatus <> @Published
                AND lm.ContentItemLanguageMetadataScheduledPublishWhen IS NULL
                AND lm.ContentItemLanguageMetadataScheduledUnpublishWhen IS NULL
                AND lm.ContentItemLanguageMetadataModifiedWhen <= GETDATE()
            ORDER BY lm.ContentItemLanguageMetadataModifiedWhen DESC, wpi.WebPageItemID
            """;

        var parameters = new QueryDataParameters
        {
            { "@WebsiteChannelID", websiteChannelId },
            { "@Published", (int)VersionStatus.Published },
        };

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(query, parameters, QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("No unpublished leaf page to deny. Refresh the demo data first.");
        }

        return (reader.GetInt32(0), reader.GetString(1));
    }
}


/// <summary>What the restricted e2e user can and cannot see.</summary>
public sealed class DemoDataRestrictedUserSummary
{
    public string UserName { get; init; }
    public int UserId { get; init; }
    public string RoleName { get; init; }
    public int WebsiteChannelId { get; init; }
    public IReadOnlyList<int> HiddenChannelIds { get; init; }
    public IReadOnlyList<int> VisibleWorkspaceIds { get; init; }
    public IReadOnlyList<string> VisibleWorkspaceNames { get; init; }
    public string DeniedPageTitle { get; init; }
    public int ReviewStepId { get; init; }
    public string ReviewStepName { get; init; }
}
