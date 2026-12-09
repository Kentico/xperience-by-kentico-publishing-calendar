using CMS.DataEngine;

using Kentico.Xperience.Labs.PublishingCalendar.Admin;

using Microsoft.Data.SqlClient;

namespace Kentico.Xperience.Labs.PublishingCalendar.Tests;

/// <summary>
/// Guards the internal Xperience logic <see cref="PublishingCalendarAccessScope"/> and
/// <see cref="PublishingCalendarDataSource.BuildVisibilityClause"/> copy: channel application names and the page ACL
/// tables. Runs against the local DancingGoat database (read only; changes are rolled back). Explicit, so the regular
/// <c>dotnet test</c> skips it; run it on every Xperience update:
/// <c>dotnet test --filter TestCategory=DancingGoatDatabase</c>.
/// Connection string: <see cref="DancingGoatDatabase"/>.
/// </summary>
[Explicit("Needs the DancingGoat database")]
[Category("DancingGoatDatabase")]
public class AccessScopeDatabaseTests
{
    private SqlConnection connection = null!;

    [SetUp]
    public async Task Open()
    {
        connection = new SqlConnection(DancingGoatDatabase.GetConnectionString());
        await connection.OpenAsync();
    }

    [TearDown]
    public async Task Close() => await connection.DisposeAsync();

    [Test]
    public async Task Every_Channel_Application_Permission_Maps_To_A_Channel()
    {
        // Rows Kentico wrote for channel applications must all resolve through our name format
        string query = $"""
            SELECT ap.ApplicationName,
                (SELECT COUNT(*) FROM {PublishingCalendarAccessScope.CHANNEL_APPLICATIONS} WHERE app.ApplicationName = ap.ApplicationName) AS Matches,
                (SELECT MAX(app.ChannelKind) FROM {PublishingCalendarAccessScope.CHANNEL_APPLICATIONS} WHERE app.ApplicationName = ap.ApplicationName) AS ChannelKind
            FROM CMS_ApplicationPermission ap
            WHERE ap.ApplicationName LIKE @WebsitePrefix + '[_]%'
                OR ap.ApplicationName LIKE @EmailPrefix + '[_]%'
                OR ap.ApplicationName LIKE @HeadlessPrefix + '[_]%'
            """;

        var rows = await ReadRows(query, PublishingCalendarAccessScope.CreateQueryParameters(0),
            r => (Name: r.GetString(0), Matches: r.GetInt32(1), Kind: r.IsDBNull(2) ? "" : r.GetString(2)));

        Assert.Multiple(() =>
        {
            Assert.That(rows.Where(r => r.Matches != 1).Select(r => r.Name), Is.Empty, "Application permissions that match no channel (or several)");
            // DancingGoat roles grant website and email channel permissions; no headless channel exists to check
            Assert.That(rows.Select(r => r.Kind), Does.Contain(PublishingCalendarAccessScope.CHANNEL_KIND_WEBSITE));
            Assert.That(rows.Select(r => r.Kind), Does.Contain(PublishingCalendarAccessScope.CHANNEL_KIND_EMAIL));
        });
    }

    [Test]
    public async Task Scope_Queries_Return_Role_Channel_And_Workspace_Permissions()
    {
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        int userId = await CreateUserInRole("DancingGoat.DigitalChannelManager", transaction);

        var permissions = await ReadRows(PublishingCalendarAccessScope.CHANNEL_PERMISSIONS_QUERY, PublishingCalendarAccessScope.CreateQueryParameters(userId),
            r => (r.GetInt32(0), r.GetString(1), r.GetString(2)), transaction);
        var workspaceIds = await ReadRows(PublishingCalendarAccessScope.WORKSPACES_QUERY, PublishingCalendarAccessScope.CreateQueryParameters(userId),
            r => r.GetInt32(0), transaction);
        var scope = PublishingCalendarAccessScope.FromPermissions(userId, permissions, workspaceIds);

        int websiteChannelId = await Scalar("SELECT WebsiteChannelChannelID FROM CMS_WebsiteChannel", transaction);
        int emailChannelId = await Scalar("SELECT EmailChannelChannelID FROM EmailLibrary_EmailChannel", transaction);
        int[] expectedWorkspaces = [.. await ReadRows("""
            SELECT WorkspaceID FROM CMS_Workspace
            WHERE WorkspaceName IN ('DancingGoat.DancingGoatEvents', 'DancingGoat.DancingGoatLtd')
            ORDER BY WorkspaceID
            """, [], r => r.GetInt32(0), transaction)];

        // DigitalChannelManager (CI repository): website View + ManagePermissions (all pages), email View, Content hub View in Events and Ltd
        Assert.Multiple(() =>
        {
            Assert.That(scope.AclChannelIds, Is.Empty);
            Assert.That(scope.ChannelIds, Is.EquivalentTo(new[] { websiteChannelId, emailChannelId }));
            Assert.That(scope.WorkspaceIds, Is.EqualTo(expectedWorkspaces));
        });
    }

    [Test]
    public async Task Every_Web_Page_Has_One_Effective_Acl_Mapping()
    {
        int unmapped = await Scalar("""
            SELECT COUNT(*) FROM CMS_WebPageItem p
            WHERE (SELECT COUNT(*) FROM CMS_WebPageAclMapping m WHERE m.WebPageAclMappingWebPageItemID = p.WebPageItemID) <> 1
            """);

        Assert.That(unmapped, Is.Zero, "CMS_WebPageAclMapping no longer holds one flattened ACL row per page");
    }

    [Test]
    public async Task Page_Acl_Display_Permission_Controls_Visible_Pages()
    {
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        int userId = await CreateUserInRole("DancingGoat.ArticleReviewer", transaction);
        int roleId = await Scalar("SELECT RoleID FROM CMS_Role WHERE RoleName = 'DancingGoat.ArticleReviewer'", transaction);
        int websiteChannelId = await Scalar("SELECT WebsiteChannelChannelID FROM CMS_WebsiteChannel", transaction);
        // Pages that inherit the channel root's permissions (pages that break inheritance, like the e2e denied page, don't)
        int pageCount = await Scalar("""
            SELECT COUNT(*) FROM CMS_ContentItem ci
            INNER JOIN CMS_WebPageItem p ON p.WebPageItemContentItemID = ci.ContentItemID
            INNER JOIN CMS_WebPageAclMapping m ON m.WebPageAclMappingWebPageItemID = p.WebPageItemID
            INNER JOIN CMS_WebPageAcl a ON a.WebPageAclID = m.WebPageAclMappingWebPageAclID
            WHERE a.WebPageAclWebPageItemID IS NULL
                AND ci.ContentItemChannelID = (SELECT WebsiteChannelChannelID FROM CMS_WebsiteChannel)
            """, transaction);

        var scope = new PublishingCalendarAccessScope(userId, false, [], [], [websiteChannelId]);
        string visiblePages = $"SELECT COUNT(*) FROM CMS_ContentItem ci WHERE 1 = 1{PublishingCalendarDataSource.BuildVisibilityClause(scope)}";
        var parameters = new QueryDataParameters();
        PublishingCalendarDataSource.AddScopeParameters(parameters, scope);

        int beforeGrant = await Scalar(visiblePages, transaction, parameters);

        // Grant the role Display on the channel root ACL
        await Execute("""
            INSERT INTO CMS_WebPageAclRole (WebPageAclRoleWebPageAclID, WebPageAclRoleRoleID, WebPageAclRoleGUID)
            SELECT a.WebPageAclID, @RoleID, NEWID()
            FROM CMS_WebPageAcl a
            INNER JOIN CMS_WebsiteChannel wc ON wc.WebsiteChannelID = a.WebPageAclWebsiteChannelID
            WHERE a.WebPageAclWebPageItemID IS NULL AND wc.WebsiteChannelChannelID = @ChannelID;
            INSERT INTO CMS_WebPageAclRolePermission (WebPageAclRolePermissionWebPageAclRoleID, WebPageAclRolePermissionPermissionName, WebPageAclRolePermissionGUID)
            SELECT r.WebPageAclRoleID, @Permission, NEWID() FROM CMS_WebPageAclRole r WHERE r.WebPageAclRoleRoleID = @RoleID;
            """, transaction, new() { { "@RoleID", roleId }, { "@ChannelID", websiteChannelId }, { "@Permission", PublishingCalendarAccessScope.WEB_PAGE_ACL_PERMISSION } });

        int afterGrant = await Scalar(visiblePages, transaction, parameters);

        Assert.Multiple(() =>
        {
            Assert.That(pageCount, Is.GreaterThan(0));
            Assert.That(beforeGrant, Is.Zero);
            Assert.That(afterGrant, Is.EqualTo(pageCount));
        });
    }

    [Test]
    public async Task Update_Scope_Queries_Return_Role_Update_Permissions()
    {
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        int userId = await CreateUserInRole("DancingGoat.ArticleReviewer", transaction);
        var parameters = PublishingCalendarAccessScope.CreateQueryParameters(userId, "Update");

        var permissions = await ReadRows(PublishingCalendarAccessScope.CHANNEL_PERMISSIONS_QUERY, parameters,
            r => (r.GetInt32(0), r.GetString(1), r.GetString(2)), transaction);
        var workspaceIds = await ReadRows(PublishingCalendarAccessScope.WORKSPACES_QUERY, parameters, r => r.GetInt32(0), transaction);
        var scope = PublishingCalendarAccessScope.FromPermissions(userId, permissions, workspaceIds, "Update");

        int websiteChannelId = await Scalar("SELECT WebsiteChannelChannelID FROM CMS_WebsiteChannel", transaction);
        int[] expectedWorkspaces = [.. await ReadRows("""
            SELECT WorkspaceID FROM CMS_Workspace
            WHERE WorkspaceName IN ('DancingGoat.DancingGoatEvents', 'DancingGoat.DancingGoatLtd')
            ORDER BY WorkspaceID
            """, [], r => r.GetInt32(0), transaction)];

        // ArticleReviewer (CI repository): website View + ManagePermissions (all pages), no email channel,
        // Content hub Update in Events and Ltd
        Assert.Multiple(() =>
        {
            Assert.That(scope.ChannelIds, Is.EqualTo(new[] { websiteChannelId }));
            Assert.That(scope.AclChannelIds, Is.Empty);
            Assert.That(scope.WorkspaceIds, Is.EqualTo(expectedWorkspaces));
        });
    }

    [Test]
    public async Task Page_Acl_Update_Needs_Read_And_Update()
    {
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        int userId = await CreateUserInRole("DancingGoat.ArticleReviewer", transaction);
        int roleId = await Scalar("SELECT RoleID FROM CMS_Role WHERE RoleName = 'DancingGoat.ArticleReviewer'", transaction);
        int websiteChannelId = await Scalar("SELECT WebsiteChannelChannelID FROM CMS_WebsiteChannel", transaction);
        int pageCount = await Scalar("""
            SELECT COUNT(*) FROM CMS_ContentItem ci
            INNER JOIN CMS_WebPageItem p ON p.WebPageItemContentItemID = ci.ContentItemID
            INNER JOIN CMS_WebPageAclMapping m ON m.WebPageAclMappingWebPageItemID = p.WebPageItemID
            INNER JOIN CMS_WebPageAcl a ON a.WebPageAclID = m.WebPageAclMappingWebPageAclID
            WHERE a.WebPageAclWebPageItemID IS NULL
                AND ci.ContentItemChannelID = (SELECT WebsiteChannelChannelID FROM CMS_WebsiteChannel)
            """, transaction);

        var scope = new PublishingCalendarAccessScope(userId, false, [], [], [websiteChannelId], "Update");
        string updatablePages = $"SELECT COUNT(*) FROM CMS_ContentItem ci WHERE 1 = 1{PublishingCalendarDataSource.BuildVisibilityClause(scope)}";
        var parameters = new QueryDataParameters();
        PublishingCalendarDataSource.AddScopeParameters(parameters, scope);

        await Execute("""
            INSERT INTO CMS_WebPageAclRole (WebPageAclRoleWebPageAclID, WebPageAclRoleRoleID, WebPageAclRoleGUID)
            SELECT a.WebPageAclID, @RoleID, NEWID()
            FROM CMS_WebPageAcl a
            INNER JOIN CMS_WebsiteChannel wc ON wc.WebsiteChannelID = a.WebPageAclWebsiteChannelID
            WHERE a.WebPageAclWebPageItemID IS NULL AND wc.WebsiteChannelChannelID = @ChannelID;
            """, transaction, new() { { "@RoleID", roleId }, { "@ChannelID", websiteChannelId } });

        // Kentico: Update needs Read too (WebPageAclPermissionEvaluator)
        await GrantRootPermission(roleId, "Update", transaction);
        int updateOnly = await Scalar(updatablePages, transaction, parameters);
        await GrantRootPermission(roleId, "Read", transaction);
        int readAndUpdate = await Scalar(updatablePages, transaction, parameters);

        Assert.Multiple(() =>
        {
            Assert.That(pageCount, Is.GreaterThan(0));
            Assert.That(updateOnly, Is.Zero);
            Assert.That(readAndUpdate, Is.EqualTo(pageCount));
        });
    }

    private async Task GrantRootPermission(int roleId, string permission, SqlTransaction transaction) =>
        await Execute("""
            INSERT INTO CMS_WebPageAclRolePermission (WebPageAclRolePermissionWebPageAclRoleID, WebPageAclRolePermissionPermissionName, WebPageAclRolePermissionGUID)
            SELECT r.WebPageAclRoleID, @Permission, NEWID() FROM CMS_WebPageAclRole r WHERE r.WebPageAclRoleRoleID = @RoleID;
            """, transaction, new() { { "@RoleID", roleId }, { "@Permission", permission } });

    private async Task<int> CreateUserInRole(string roleName, SqlTransaction transaction) =>
        await Scalar("""
            INSERT INTO CMS_User (UserName, UserEnabled, UserGUID, UserLastModified, UserIsExternal, UserAdministrationAccess, UserIsPendingRegistration)
            VALUES (CONCAT('calendar-scope-test-', NEWID()), 1, NEWID(), GETDATE(), 0, 1, 0);
            DECLARE @UserID int = SCOPE_IDENTITY();
            INSERT INTO CMS_UserRole (UserID, RoleID) SELECT @UserID, RoleID FROM CMS_Role WHERE RoleName = @RoleName;
            SELECT @UserID;
            """, transaction, new() { { "@RoleName", roleName } });

    [Test]
    public async Task Workflow_Options_Follow_Visible_Content_Types()
    {
        // Each workflow's own content types list that workflow and no other workflow scoped only to other types
        var workflowTypes = await ReadRows("""
            SELECT ContentWorkflowContentTypeContentWorkflowID, ContentWorkflowContentTypeContentTypeID
            FROM CMS_ContentWorkflowContentType
            """, [], r => (WorkflowId: r.GetInt32(0), TypeId: r.GetInt32(1)));
        Assume.That(workflowTypes, Is.Not.Empty, "DancingGoat has workflows scoped to content types");

        var scope = new PublishingCalendarAccessScope(0, false, [], [], []);

        foreach (var workflow in workflowTypes.GroupBy(t => t.WorkflowId))
        {
            int[] typeIds = [.. workflow.Select(t => t.TypeId)];
            int[] expected = [.. workflowTypes.Where(t => typeIds.Contains(t.TypeId)).Select(t => t.WorkflowId).Distinct().Order()];

            var parameters = new QueryDataParameters { { "@FinalWorkflowStep", 4 } };
            PublishingCalendarDataSource.AddScopeParameters(parameters, scope);
            int[] actual = [.. (await ReadRows(PublishingCalendarDataSource.BuildWorkflowOptionsQuery(scope, typeIds), parameters, r => r.GetInt32(0)))
                .Distinct().Order()];

            Assert.That(actual, Is.EqualTo(expected), $"Workflow {workflow.Key}");
        }

        var none = new QueryDataParameters { { "@FinalWorkflowStep", 4 } };
        PublishingCalendarDataSource.AddScopeParameters(none, scope);
        Assert.That(await ReadRows(PublishingCalendarDataSource.BuildWorkflowOptionsQuery(scope, []), none, r => r.GetInt32(0)), Is.Empty);
    }

    private async Task<int> Scalar(string query, SqlTransaction? transaction = null, QueryDataParameters? parameters = null)
    {
        await using var command = CreateCommand(query, transaction, parameters);

        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task Execute(string query, SqlTransaction transaction, QueryDataParameters parameters)
    {
        await using var command = CreateCommand(query, transaction, parameters);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<List<T>> ReadRows<T>(string query, QueryDataParameters parameters, Func<SqlDataReader, T> read, SqlTransaction? transaction = null)
    {
        await using var command = CreateCommand(query, transaction, parameters);
        await using var reader = await command.ExecuteReaderAsync();

        var rows = new List<T>();
        while (await reader.ReadAsync())
        {
            rows.Add(read(reader));
        }

        return rows;
    }

    private SqlCommand CreateCommand(string query, SqlTransaction? transaction, QueryDataParameters? parameters)
    {
        var command = new SqlCommand(query, connection, transaction);
        foreach (var parameter in parameters ?? [])
        {
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        }

        return command;
    }
}
