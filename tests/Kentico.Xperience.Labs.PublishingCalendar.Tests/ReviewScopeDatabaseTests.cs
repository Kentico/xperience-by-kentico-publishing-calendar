using CMS.ContentWorkflowEngine.Internal;
using CMS.Core;
using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Labs.PublishingCalendar.Admin;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Kentico.Xperience.Labs.PublishingCalendar.Tests;

/// <summary>
/// Guards "Waiting on my review" against the local DancingGoat database: the <c>.Internal</c>
/// <see cref="IWorkflowStepRoleArbiter"/> (resolved from an initialized Xperience, as the admin does) and the steps
/// <see cref="PublishingCalendarReviewScope"/> builds from it, plus the content <c>Update</c> scope. Creates a temporary
/// user in <c>DancingGoat.ArticleReviewer</c> and deletes it afterwards. Explicit like <see cref="AccessScopeDatabaseTests"/>;
/// run on every Xperience update: <c>dotnet test --filter TestCategory=DancingGoatDatabase</c>.
/// </summary>
[Explicit("Needs the DancingGoat database")]
[Category("DancingGoatDatabase")]
public class ReviewScopeDatabaseTests
{
    private const string REVIEWER_ROLE = "DancingGoat.ArticleReviewer";

    private IHost? host;
    private int userId;

    [OneTimeSetUp]
    public void InitializeXperience()
    {
        if (host is not null)
        {
            return;
        }

        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:CMSConnectionString"] = DancingGoatDatabase.GetConnectionString(),
        });

        CMSApplication.PreInit(false);
        Service.MergeDescriptors(builder.Services);
        host = builder.Build();
        Service.SetProvider(host.Services);
        CMSApplication.Init();
    }

    [OneTimeTearDown]
    public void DisposeHost() => host?.Dispose();

    [SetUp]
    public async Task CreateReviewer()
    {
        await using var connection = new SqlConnection(DancingGoatDatabase.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand("""
            INSERT INTO CMS_User (UserName, UserEnabled, UserGUID, UserLastModified, UserIsExternal, UserAdministrationAccess, UserIsPendingRegistration)
            VALUES (CONCAT('calendar-review-test-', NEWID()), 1, NEWID(), GETDATE(), 0, 1, 0);
            DECLARE @UserID int = SCOPE_IDENTITY();
            INSERT INTO CMS_UserRole (UserID, RoleID) SELECT @UserID, RoleID FROM CMS_Role WHERE RoleName = @RoleName;
            SELECT @UserID;
            """, connection);
        command.Parameters.AddWithValue("@RoleName", REVIEWER_ROLE);
        userId = Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [TearDown]
    public async Task DeleteReviewer()
    {
        await using var connection = new SqlConnection(DancingGoatDatabase.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand("""
            DELETE FROM CMS_UserRole WHERE UserID = @UserID;
            DELETE FROM CMS_User WHERE UserID = @UserID;
            """, connection);
        command.Parameters.AddWithValue("@UserID", userId);
        await command.ExecuteNonQueryAsync();
    }

    [Test]
    public async Task Arbiter_Steps_Are_Step_Roles_And_Final_Step_Without_Draft()
    {
        var arbiter = Service.Resolve<IWorkflowStepRoleArbiter>();

        var review = await PublishingCalendarReviewScope.Load(userId, false, arbiter, CancellationToken.None);

        // CI repository: ArticleReviewer works in "Ready for review" and "Ready for publishing" of the Article review
        // workflow; the final step maps to the last custom step ("Ready for publishing"). Draft steps (the arbiter allows
        // everyone) are left out. No full-control role; the other workflows' steps belong to Administrator.
        int[] expected = await Ids("""
            SELECT s.ContentWorkflowStepID FROM CMS_ContentWorkflowStep s
            INNER JOIN CMS_ContentWorkflow w ON w.ContentWorkflowID = s.ContentWorkflowStepWorkflowID
            WHERE w.ContentWorkflowName = 'DancingGoat.ArticleReview'
                AND (s.ContentWorkflowStepName IN ('DancingGoat.ReadyForReview', 'DancingGoat.ReadyForPublishing') OR s.ContentWorkflowStepType = 4)
            """);
        int[] draftSteps = await Ids("SELECT ContentWorkflowStepID FROM CMS_ContentWorkflowStep WHERE ContentWorkflowStepType = 1");

        // Draft is allowed by Kentico; the calendar leaves it out on purpose
        bool draftAllowed = await arbiter.CanWorkWithContentItemInStep(userId, draftSteps[0]);

        Assert.Multiple(() =>
        {
            Assert.That(expected, Has.Length.EqualTo(3));
            Assert.That(review.StepIds, Is.EquivalentTo(expected));
            Assert.That(draftAllowed, Is.True);
            Assert.That(review.StepIds, Has.No.AnyOf(draftSteps));
        });
    }

    [Test]
    public async Task Update_Scope_Follows_Role_Update_Permissions()
    {
        var review = await PublishingCalendarReviewScope.Load(userId, false, Service.Resolve<IWorkflowStepRoleArbiter>(), CancellationToken.None);

        int websiteChannelId = (await Ids("SELECT WebsiteChannelChannelID FROM CMS_WebsiteChannel")).Single();
        int[] workspaces = await Ids("""
            SELECT WorkspaceID FROM CMS_Workspace
            WHERE WorkspaceName IN ('DancingGoat.DancingGoatEvents', 'DancingGoat.DancingGoatLtd')
            ORDER BY WorkspaceID
            """);

        // ArticleReviewer (CI repository): website ManagePermissions (all pages), Content hub Update in Events and Ltd, no email channel
        Assert.Multiple(() =>
        {
            Assert.That(review.UpdateScope.Permission, Is.EqualTo(SystemPermissions.UPDATE));
            Assert.That(review.UpdateScope.IsAdministrator, Is.False);
            Assert.That(review.UpdateScope.ChannelIds, Is.EqualTo(new[] { websiteChannelId }));
            Assert.That(review.UpdateScope.AclChannelIds, Is.Empty);
            Assert.That(review.UpdateScope.WorkspaceIds, Is.EqualTo(workspaces));
        });
    }

    [Test]
    public async Task Administrator_Has_Every_Step_Through_Full_Control()
    {
        int administratorId = (await Ids("SELECT UserID FROM CMS_User WHERE UserName = 'administrator'")).Single();
        int[] nonDraft = await Ids("SELECT ContentWorkflowStepID FROM CMS_ContentWorkflowStep WHERE ContentWorkflowStepType <> 1");

        var review = await PublishingCalendarReviewScope.Load(administratorId, true, Service.Resolve<IWorkflowStepRoleArbiter>(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(review.StepIds, Is.EquivalentTo(nonDraft));
            Assert.That(review.UpdateScope.IsAdministrator, Is.True);
        });
    }

    private static async Task<int[]> Ids(string query)
    {
        await using var connection = new SqlConnection(DancingGoatDatabase.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand(query, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var ids = new List<int>();
        while (await reader.ReadAsync())
        {
            ids.Add(reader.GetInt32(0));
        }

        return [.. ids];
    }
}
