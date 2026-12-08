using System.Data;

using CMS.DataEngine;
using CMS.Membership;
using CMS.Websites;

using Kentico.Xperience.Admin.Base.UIPages;
using Kentico.Xperience.Admin.DigitalMarketing.UIPages;
using Kentico.Xperience.Admin.Headless.UIPages;
using Kentico.Xperience.Admin.Websites.UIPages;

namespace Kentico.Xperience.Labs.PublishingCalendar.Admin;

/// <summary>
/// What the current admin user may see in the calendar, computed once per request.
/// Administrators see everything. Everyone else sees:
/// reusable items in workspaces with Content hub <c>View</c>;
/// email and headless channel items with the channel's <c>View</c>;
/// website channel items with the channel's <c>ManagePermissions</c> (all pages), or with <c>View</c>
/// plus the page ACL <c>Display</c> permission.
/// </summary>
/// <remarks>
/// Re-implements internal Xperience logic (no public bulk API): channel application names
/// <c>&lt;prefix&gt;_&lt;lower-case channel GUID&gt;</c> and the page ACL tables. Guarded by the
/// <c>DancingGoatDatabase</c> integration tests; run them on every Xperience update.
/// </remarks>
/// <param name="UserId">Current user, passed to SQL as <c>@UserID</c> for the page ACL check.</param>
/// <param name="IsAdministrator">Sees everything; no SQL predicate.</param>
/// <param name="WorkspaceIds">Workspaces with Content hub <c>View</c>.</param>
/// <param name="ChannelIds">Channels whose items are all visible: email/headless with <c>View</c>, website with <c>ManagePermissions</c>.</param>
/// <param name="AclChannelIds">Website channels with <c>View</c> only: pages need the page ACL <c>Display</c> permission.</param>
internal sealed record PublishingCalendarAccessScope(
    int UserId,
    bool IsAdministrator,
    IReadOnlyCollection<int> WorkspaceIds,
    IReadOnlyCollection<int> ChannelIds,
    IReadOnlyCollection<int> AclChannelIds)
{
    /// <summary>Page ACL permission enough to see a page in the calendar (decision: <c>Display</c>, not <c>Read</c>).</summary>
    public const string WEB_PAGE_ACL_PERMISSION = WebPageAclPermissions.DISPLAY;

    internal const string CHANNEL_KIND_WEBSITE = "Website";
    internal const string CHANNEL_KIND_EMAIL = "Email";
    internal const string CHANNEL_KIND_HEADLESS = "Headless";

    public static readonly PublishingCalendarAccessScope Administrator = new(0, true, [], [], []);

    /// <summary>Channels the user can see at least some items of.</summary>
    public IEnumerable<int> VisibleChannelIds => ChannelIds.Concat(AclChannelIds).Distinct();

    /// <summary>
    /// Each channel's application name: prefix + "_" + lower-case channel GUID (Kentico's
    /// <c>DynamicApplicationHelper.GetUniqueIdentifier</c>). Alias <c>app(ChannelID, ChannelKind, ApplicationName)</c>.
    /// </summary>
    internal const string CHANNEL_APPLICATIONS = """
        (
            SELECT wc.WebsiteChannelChannelID, 'Website', @WebsitePrefix + '_' + LOWER(CONVERT(nvarchar(36), wc.WebsiteChannelGUID))
            FROM CMS_WebsiteChannel wc
            UNION ALL
            SELECT ec.EmailChannelChannelID, 'Email', @EmailPrefix + '_' + LOWER(CONVERT(nvarchar(36), ec.EmailChannelGUID))
            FROM EmailLibrary_EmailChannel ec
            UNION ALL
            SELECT hc.HeadlessChannelChannelID, 'Headless', @HeadlessPrefix + '_' + LOWER(CONVERT(nvarchar(36), hc.HeadlessChannelGUID))
            FROM CMS_HeadlessChannel hc
        ) app(ChannelID, ChannelKind, ApplicationName)
        """;

    /// <summary>Channel application permissions (<c>View</c>, <c>ManagePermissions</c>) of the user's roles, per channel.</summary>
    internal const string CHANNEL_PERMISSIONS_QUERY = $"""
        SELECT DISTINCT app.ChannelID, app.ChannelKind, ap.PermissionName
        FROM {CHANNEL_APPLICATIONS}
        INNER JOIN CMS_ApplicationPermission ap
            ON ap.ApplicationName = app.ApplicationName
            AND ap.PermissionName IN (@ViewPermission, @ManagePermissionsPermission)
        INNER JOIN CMS_UserRole ur
            ON ur.RoleID = ap.RoleID AND ur.UserID = @UserID
        """;

    /// <summary>Workspaces with Content hub <c>View</c> (Kentico's <c>WorkspaceRetriever.GetUserWorkspacesQuery</c>).</summary>
    internal const string WORKSPACES_QUERY = """
        SELECT DISTINCT p.WorkspaceDataPermissionWorkspaceID AS WorkspaceID
        FROM CMS_WorkspaceDataPermission p
        INNER JOIN CMS_UserRole ur
            ON ur.RoleID = p.WorkspaceDataPermissionRoleID AND ur.UserID = @UserID
        WHERE p.WorkspaceDataPermissionApplicationName = @ContentHubApplication
            AND p.WorkspaceDataPermissionPermissionName = @ViewPermission
        """;

    internal static QueryDataParameters CreateQueryParameters(int userId) => new()
    {
        { "@UserID", userId },
        { "@WebsitePrefix", WebPagesApplication.IDENTIFIER },
        { "@EmailPrefix", EmailChannelApplication.IDENTIFIER },
        { "@HeadlessPrefix", HeadlessChannelApplication.IDENTIFIER },
        { "@ContentHubApplication", ContentHubApplication.IDENTIFIER },
        { "@ViewPermission", SystemPermissions.VIEW },
        { "@ManagePermissionsPermission", WebsiteChannelUIPermissions.MANAGE_PERMISSIONS },
    };

    /// <summary>Scope of a non-administrator user, from the user's roles.</summary>
    public static async Task<PublishingCalendarAccessScope> Load(int userId, CancellationToken cancellationToken)
    {
        var permissions = new List<(int ChannelId, string Kind, string Permission)>();
        var workspaceIds = new List<int>();

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(
            $"{CHANNEL_PERMISSIONS_QUERY}; {WORKSPACES_QUERY}",
            CreateQueryParameters(userId), QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            permissions.Add((reader.GetInt32("ChannelID"), reader.GetString("ChannelKind"), reader.GetString("PermissionName")));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            workspaceIds.Add(reader.GetInt32("WorkspaceID"));
        }

        return FromPermissions(userId, permissions, workspaceIds);
    }

    /// <summary>
    /// Website: <c>ManagePermissions</c> → all pages (Kentico checks it before <c>View</c>), else <c>View</c> → page ACL.
    /// Email / headless: <c>View</c> → all items. Anything else (unknown channel kinds) stays hidden.
    /// </summary>
    internal static PublishingCalendarAccessScope FromPermissions(
        int userId,
        IEnumerable<(int ChannelId, string Kind, string Permission)> channelPermissions,
        IEnumerable<int> workspaceIds)
    {
        var all = new SortedSet<int>();
        var acl = new SortedSet<int>();

        foreach (var group in channelPermissions.GroupBy(p => (p.ChannelId, p.Kind)))
        {
            var names = group.Select(p => p.Permission).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (group.Key.Kind == CHANNEL_KIND_WEBSITE)
            {
                if (names.Contains(WebsiteChannelUIPermissions.MANAGE_PERMISSIONS))
                {
                    all.Add(group.Key.ChannelId);
                }
                else if (names.Contains(SystemPermissions.VIEW))
                {
                    acl.Add(group.Key.ChannelId);
                }
            }
            else if (group.Key.Kind is CHANNEL_KIND_EMAIL or CHANNEL_KIND_HEADLESS && names.Contains(SystemPermissions.VIEW))
            {
                all.Add(group.Key.ChannelId);
            }
        }

        return new(userId, false, [.. new SortedSet<int>(workspaceIds)], [.. all], [.. acl]);
    }
}
