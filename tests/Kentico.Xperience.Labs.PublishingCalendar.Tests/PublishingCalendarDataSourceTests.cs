using System.Globalization;

using Kentico.Xperience.Labs.PublishingCalendar.Admin;

namespace Kentico.Xperience.Labs.PublishingCalendar.Tests;

public class PublishingCalendarDataSourceTests
{
    private static readonly PublishingCalendarAccessScope administrator = PublishingCalendarAccessScope.Administrator;

    private static PublishingCalendarAccessScope Scope(int[] workspaceIds, int[] channelIds, int[] aclChannelIds) =>
        new(42, false, workspaceIds, channelIds, aclChannelIds);

    [Test]
    public void BuildFilterClause_No_Filters_Returns_Empty() => Assert.Multiple(() =>
                                                                     {
                                                                         Assert.That(PublishingCalendarDataSource.BuildFilterClause(null, administrator), Is.Empty);
                                                                         Assert.That(PublishingCalendarDataSource.BuildFilterClause(new(null, [], null), administrator), Is.Empty);
                                                                     });

    [Test]
    public void BuildFilterClause_ContentTypes_Distinct_Ids()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(new([3, 1, 3], null, null), administrator);

        Assert.That(clause, Is.EqualTo(" AND ci.ContentItemContentTypeID IN (3,1)"));
    }

    [Test]
    public void BuildFilterClause_Channels_Includes_Content_Hub_As_Null_Channel()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(
            new(null, [5, PublishingCalendarChannelOption.CONTENT_HUB_CHANNEL_ID], null), administrator);

        Assert.That(clause, Is.EqualTo(" AND (ci.ContentItemChannelID IN (5) OR ci.ContentItemChannelID IS NULL)"));
    }

    [Test]
    public void BuildFilterClause_Only_Content_Hub_Channel()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(
            new(null, [PublishingCalendarChannelOption.CONTENT_HUB_CHANNEL_ID], null), administrator);

        Assert.That(clause, Is.EqualTo(" AND (ci.ContentItemChannelID IS NULL)"));
    }

    [Test]
    public void BuildFilterClause_Workspaces_Narrow_Only_Content_Hub_Items()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(new(null, [5], null, WorkspaceIds: [3, 2, 3]), administrator);

        Assert.That(clause, Is.EqualTo(
            " AND (ci.ContentItemChannelID IN (5) OR (ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN (3,2)))"));
    }

    [Test]
    public void BuildFilterClause_Workspaces_Without_Channels()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(new(null, null, null, WorkspaceIds: [4]), administrator);

        Assert.That(clause, Is.EqualTo(" AND ((ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN (4)))"));
    }

    [Test]
    public void BuildFilterClause_Whole_Content_Hub_Ignores_Workspaces()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(
            new(null, [PublishingCalendarChannelOption.CONTENT_HUB_CHANNEL_ID], null, WorkspaceIds: [4]), administrator);

        Assert.That(clause, Is.EqualTo(" AND (ci.ContentItemChannelID IS NULL)"));
    }

    [Test]
    public void BuildFilterClause_Empty_Workspaces_Returns_Empty() =>
        Assert.That(PublishingCalendarDataSource.BuildFilterClause(new(null, null, null, WorkspaceIds: []), administrator), Is.Empty);

    [Test]
    public void BuildFilterClause_Workspaces_Then_Visibility()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(new(null, null, null, WorkspaceIds: [4]), Scope([4], [], []));

        Assert.That(clause, Is.EqualTo(
            " AND ((ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN (4)))"
            + " AND ((ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN (4)))"));
    }

    [Test]
    public void BuildFilterClause_Locked_Only() => Assert.Multiple(() =>
    {
        Assert.That(PublishingCalendarDataSource.BuildFilterClause(new(null, null, null, LockedOnly: true), administrator),
            Is.EqualTo(" AND lm.ContentItemLanguageMetadataLockedByUserID IS NOT NULL"));
        Assert.That(PublishingCalendarDataSource.BuildFilterClause(new([1], null, null, LockedOnly: true), administrator),
            Is.EqualTo(" AND ci.ContentItemContentTypeID IN (1) AND lm.ContentItemLanguageMetadataLockedByUserID IS NOT NULL"));
        Assert.That(PublishingCalendarDataSource.BuildFilterClause(new(null, null, null, LockedOnly: false), administrator), Is.Empty);
    });

    [Test]
    public void ApplyContentLocking_Drops_Locked_Only_When_Off()
    {
        var filters = new PublishingCalendarFilters([1], null, null, LockedOnly: true);

        Assert.Multiple(() =>
        {
            Assert.That(PublishingCalendarDataSource.ApplyContentLocking(filters, true), Is.SameAs(filters));
            Assert.That(PublishingCalendarDataSource.ApplyContentLocking(filters, false), Is.EqualTo(filters with { LockedOnly = false }));
            Assert.That(PublishingCalendarDataSource.ApplyContentLocking(null, false), Is.Null);
            Assert.That(PublishingCalendarDataSource.BuildFilterClause(PublishingCalendarDataSource.ApplyContentLocking(filters, false), administrator),
                Does.Not.Contain("LockedByUserID"));
        });
    }

    [Test]
    public void BuildWorkflowStepCountsQuery_Follows_Workspace_And_Locked_Filters()
    {
        string query = PublishingCalendarDataSource.BuildWorkflowStepCountsQuery(
            [Day(0)], new(null, null, [7], WorkspaceIds: [4], LockedOnly: true), administrator);

        Assert.Multiple(() =>
        {
            Assert.That(query, Does.Contain("ci.ContentItemWorkspaceID IN (4)"));
            Assert.That(query, Does.Contain("LockedByUserID IS NOT NULL"));
            Assert.That(query, Does.Not.Contain("ContentWorkflowStepID IN (7)"));
        });
    }

    [Test]
    public void BuildWorkspaceOptionsWhere_Follows_Scope() => Assert.Multiple(() =>
    {
        Assert.That(PublishingCalendarDataSource.BuildWorkspaceOptionsWhere(administrator), Is.Empty);
        Assert.That(PublishingCalendarDataSource.BuildWorkspaceOptionsWhere(Scope([], [1], [])), Is.EqualTo("WHERE 1 = 0"));
        Assert.That(PublishingCalendarDataSource.BuildWorkspaceOptionsWhere(Scope([2, 5], [], [])), Is.EqualTo("WHERE WorkspaceID IN (2,5)"));
    });

    [Test]
    public void BuildFilterClause_Combines_Filters_With_And()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(new([1], [2], [7, 8]), administrator);

        Assert.That(clause, Is.EqualTo(
            " AND ci.ContentItemContentTypeID IN (1)"
            + " AND (ci.ContentItemChannelID IN (2))"
            + " AND lm.ContentItemLanguageMetadataContentWorkflowStepID IN (7,8)"));
    }

    [Test]
    public void BuildFilterClause_Languages_Distinct_Ids()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(new(null, null, null, [2, 1, 2]), administrator);

        Assert.That(clause, Is.EqualTo(" AND lm.ContentItemLanguageMetadataContentLanguageID IN (2,1)"));
    }

    [Test]
    public void BuildFilterClause_Empty_Languages_Returns_Empty() =>
        Assert.That(PublishingCalendarDataSource.BuildFilterClause(new(null, null, null, []), administrator), Is.Empty);

    [Test]
    public void BuildFilterClause_Combines_Language_With_Other_Filters()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(new([1], [2], null, [3]), administrator);

        Assert.That(clause, Is.EqualTo(
            " AND ci.ContentItemContentTypeID IN (1)"
            + " AND (ci.ContentItemChannelID IN (2))"
            + " AND lm.ContentItemLanguageMetadataContentLanguageID IN (3)"));
    }

    [Test]
    public void BuildEventsCte_Adds_Day_Values_And_Filters()
    {
        PublishingCalendarDay[] days =
        [
            new("2026-11-01", DateTimeOffset.Parse("2026-11-01T00:00:00Z", CultureInfo.InvariantCulture), DateTimeOffset.Parse("2026-11-02T00:00:00Z", CultureInfo.InvariantCulture)),
            new("2026-11-02", DateTimeOffset.Parse("2026-11-02T00:00:00Z", CultureInfo.InvariantCulture), DateTimeOffset.Parse("2026-11-03T00:00:00Z", CultureInfo.InvariantCulture)),
        ];

        string cte = PublishingCalendarDataSource.BuildEventsCte(days, new([4], null, null), administrator);

        Assert.Multiple(() =>
        {
            Assert.That(cte, Does.Contain("(VALUES (@DayKey0, @DayStart0, @DayEnd0), (@DayKey1, @DayStart1, @DayEnd1))"));
            Assert.That(cte, Does.Contain("AND ci.ContentItemContentTypeID IN (4)"));
            Assert.That(cte, Does.Not.Contain("{0}"));
            Assert.That(cte, Does.Not.Contain("{1}"));
        });
    }

    [Test]
    public void CreateBaseParameters_Uses_Server_Local_Range_And_Day_Parameters()
    {
        var start = DateTimeOffset.Parse("2026-11-01T00:00:00+02:00", CultureInfo.InvariantCulture);
        PublishingCalendarDay[] days =
        [
            new("2026-11-02", start.AddDays(1), start.AddDays(2)),
            new("2026-11-01", start, start.AddDays(1)),
        ];

        var parameters = PublishingCalendarDataSource.CreateBaseParameters(days, administrator);
        object? Value(string name) => parameters.Single(p => p.Name == name).Value;

        Assert.Multiple(() =>
        {
            Assert.That(Value("@RangeStart"), Is.EqualTo(start.LocalDateTime));
            Assert.That(Value("@RangeEnd"), Is.EqualTo(start.AddDays(2).LocalDateTime));
            Assert.That(Value("@DayKey0"), Is.EqualTo("2026-11-02"));
            Assert.That(Value("@DayStart1"), Is.EqualTo(start.LocalDateTime));
            Assert.That(Value("@DayEnd1"), Is.EqualTo(start.AddDays(1).LocalDateTime));
        });
    }

    [TestCase("Ann", "Lee", "alee", ExpectedResult = "Ann Lee")]
    [TestCase("Ann", "", "alee", ExpectedResult = "Ann")]
    [TestCase("", "", "alee", ExpectedResult = "alee")]
    public string FormatUserName_Prefers_Full_Name(string firstName, string lastName, string userName) =>
        PublishingCalendarDataSource.FormatUserName(firstName, lastName, userName);

    [Test]
    public void ToServerOffset_Treats_Value_As_Server_Local_Time()
    {
        var value = new DateTime(2026, 11, 18, 10, 30, 0, DateTimeKind.Unspecified);

        var result = PublishingCalendarDataSource.ToServerOffset(value);

        Assert.Multiple(() =>
        {
            Assert.That(result.DateTime, Is.EqualTo(value));
            Assert.That(result.Offset, Is.EqualTo(TimeZoneInfo.Local.GetUtcOffset(value)));
        });
    }

    private static readonly DateTimeOffset dayStart = DateTimeOffset.Parse("2026-11-01T00:00:00+01:00", CultureInfo.InvariantCulture);

    private static PublishingCalendarDay Day(int offset, string? key = null) =>
        new(key ?? dayStart.AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), dayStart.AddDays(offset), dayStart.AddDays(offset + 1));

    [Test]
    public void ValidateDays_Keeps_Calendar_Month()
    {
        var days = Enumerable.Range(0, 42).Select(i => Day(i));

        Assert.That(PublishingCalendarDataSource.ValidateDays(days), Has.Length.EqualTo(42));
    }

    [Test]
    public void ValidateDays_Null_Or_Empty_Returns_None() => Assert.Multiple(() =>
    {
        Assert.That(PublishingCalendarDataSource.ValidateDays(null), Is.Empty);
        Assert.That(PublishingCalendarDataSource.ValidateDays([null]), Is.Empty);
    });

    [Test]
    public void ValidateDays_Drops_Invalid_Days()
    {
        PublishingCalendarDay[] days =
        [
            Day(0),
            Day(1, key: ""),
            new("2026-12-01", dayStart.AddDays(1), dayStart),
            new("2026-12-02", dayStart, dayStart.AddHours(27)),
            new("1899-12-31", new DateTimeOffset(1899, 12, 31, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Day(2, key: "2026-11-01"),
            Day(3),
        ];

        Assert.That(PublishingCalendarDataSource.ValidateDays(days).Select(d => d.Key), Is.EqualTo(new[] { "2026-11-01", "2026-11-04" }));
    }

    [TestCase("day-0")]
    [TestCase("2026-1-01")]
    [TestCase("2026-13-01")]
    [TestCase("2026-11-01x")]
    [TestCase(" 2026-11-01")]
    [TestCase("2026/11/01")]
    public void ValidateDays_Drops_Keys_Not_In_Day_Format(string key) =>
        Assert.That(PublishingCalendarDataSource.ValidateDays([Day(0, key)]), Is.Empty);

    [Test]
    public void ValidateDays_Drops_Oversized_Key() =>
        Assert.That(PublishingCalendarDataSource.ValidateDays([Day(0, new string('x', 100_000))]), Is.Empty);

    [Test]
    public void BuildWorkflowContentTypeClause_Administrator_Adds_Nothing() =>
        Assert.That(PublishingCalendarDataSource.BuildWorkflowContentTypeClause(administrator, []), Is.Empty);

    [Test]
    public void BuildWorkflowContentTypeClause_No_Visible_Types_Hides_All() =>
        Assert.That(PublishingCalendarDataSource.BuildWorkflowContentTypeClause(Scope([1], [], []), []), Is.EqualTo(" AND 1 = 0"));

    [Test]
    public void BuildWorkflowOptionsQuery_Limits_To_Visible_Content_Types()
    {
        string query = PublishingCalendarDataSource.BuildWorkflowOptionsQuery(Scope([1], [], []), [5, 3, 5]);

        Assert.Multiple(() =>
        {
            Assert.That(query, Does.Contain("wct.ContentWorkflowContentTypeContentWorkflowID = w.ContentWorkflowID"));
            Assert.That(query, Does.Contain("wct.ContentWorkflowContentTypeContentTypeID IN (5,3)"));
        });
    }

    [Test]
    public void ValidateDays_Allows_Dst_Day() =>
        Assert.That(PublishingCalendarDataSource.ValidateDays([new("2026-11-01", dayStart, dayStart.AddHours(25))]), Has.Length.EqualTo(1));

    [Test]
    public void ValidateDays_Caps_Day_Count()
    {
        var days = Enumerable.Range(0, PublishingCalendarDataSource.MAX_DAYS + 10).Select(i => Day(i));

        Assert.That(PublishingCalendarDataSource.ValidateDays(days), Has.Length.EqualTo(PublishingCalendarDataSource.MAX_DAYS));
    }

    [Test]
    public void ValidateDays_Rejects_Range_Wider_Than_Max_Days() =>
        Assert.That(PublishingCalendarDataSource.ValidateDays([Day(0), Day(PublishingCalendarDataSource.MAX_DAYS + 1)]), Is.Empty);

    [Test]
    public void AreFiltersValid_Caps_Ids_Per_Filter()
    {
        int[] max = [.. Enumerable.Range(1, PublishingCalendarDataSource.MAX_FILTER_IDS)];
        int[] tooMany = [.. Enumerable.Range(1, PublishingCalendarDataSource.MAX_FILTER_IDS + 1)];

        Assert.Multiple(() =>
        {
            Assert.That(PublishingCalendarDataSource.AreFiltersValid(null), Is.True);
            Assert.That(PublishingCalendarDataSource.AreFiltersValid(new(max, max, max, max)), Is.True);
            Assert.That(PublishingCalendarDataSource.AreFiltersValid(new(null, null, null, tooMany)), Is.False);
            Assert.That(PublishingCalendarDataSource.AreFiltersValid(new(null, tooMany, null)), Is.False);
            Assert.That(PublishingCalendarDataSource.AreFiltersValid(new(null, null, null, null, max)), Is.True);
            Assert.That(PublishingCalendarDataSource.AreFiltersValid(new(null, null, null, null, tooMany)), Is.False);
        });
    }

    [Test]
    public void BuildVisibilityClause_Administrator_Returns_Empty() => Assert.Multiple(() =>
    {
        Assert.That(PublishingCalendarDataSource.BuildVisibilityClause(administrator), Is.Empty);
        Assert.That(PublishingCalendarDataSource.BuildChannelOptionsWhere(administrator), Is.Empty);
    });

    [Test]
    public void BuildVisibilityClause_No_Permissions_Matches_Nothing() => Assert.Multiple(() =>
    {
        var scope = Scope([], [], []);

        Assert.That(PublishingCalendarDataSource.BuildVisibilityClause(scope), Is.EqualTo(" AND 1 = 0"));
        Assert.That(PublishingCalendarDataSource.BuildChannelOptionsWhere(scope), Is.EqualTo("WHERE 1 = 0"));
        Assert.That(PublishingCalendarDataSource.BuildFilterClause(null, scope), Is.EqualTo(" AND 1 = 0"));
    });

    [Test]
    public void BuildVisibilityClause_Workspaces_Only_Reusable_Items()
    {
        string clause = PublishingCalendarDataSource.BuildVisibilityClause(Scope([3, 1], [], []));

        Assert.That(clause, Is.EqualTo(" AND ((ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN (3,1)))"));
    }

    [Test]
    public void BuildVisibilityClause_Full_Channels_Without_Acl()
    {
        string clause = PublishingCalendarDataSource.BuildVisibilityClause(Scope([], [1, 2], []));

        Assert.Multiple(() =>
        {
            Assert.That(clause, Is.EqualTo(" AND (ci.ContentItemChannelID IN (1,2))"));
            Assert.That(clause, Does.Not.Contain("@UserID"));
        });
    }

    [Test]
    public void BuildVisibilityClause_Mixed_Sets_Or_Branches_With_Acl_Check()
    {
        string clause = PublishingCalendarDataSource.BuildVisibilityClause(Scope([4], [1], [2]));

        Assert.Multiple(() =>
        {
            Assert.That(clause, Does.StartWith(
                " AND ((ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN (4))"
                + " OR ci.ContentItemChannelID IN (1)"
                + " OR (ci.ContentItemChannelID IN (2) AND EXISTS ("));
            Assert.That(clause, Does.Contain(PublishingCalendarDataSource.BuildWebPageAclExists("Display")));
            Assert.That(clause, Does.Contain("aclur.UserID = @UserID"));
            Assert.That(clause, Does.Contain("= @WebPageAclDisplay"));
            Assert.That(clause, Does.EndWith(")))"));
            Assert.That(clause, Does.Not.Contain("IN ()"));
        });
    }

    [Test]
    public void BuildFilterClause_Appends_Visibility_After_Filters()
    {
        string clause = PublishingCalendarDataSource.BuildFilterClause(new([1], null, null), Scope([], [5], []));

        Assert.That(clause, Is.EqualTo(" AND ci.ContentItemContentTypeID IN (1) AND (ci.ContentItemChannelID IN (5))"));
    }

    [Test]
    public void BuildChannelOptionsWhere_Lists_Full_And_Acl_Channels() =>
        Assert.That(PublishingCalendarDataSource.BuildChannelOptionsWhere(Scope([1], [3], [2, 3])), Is.EqualTo("WHERE ChannelID IN (3,2)"));

    [Test]
    public void AddScopeParameters_User_And_Display_Permission_For_Non_Administrators() => Assert.Multiple(() =>
    {
        var adminParameters = new CMS.DataEngine.QueryDataParameters();
        PublishingCalendarDataSource.AddScopeParameters(adminParameters, administrator);
        var user = new CMS.DataEngine.QueryDataParameters();
        PublishingCalendarDataSource.AddScopeParameters(user, Scope([], [], [1]));

        Assert.That(adminParameters, Is.Empty);
        Assert.That(user.Single(p => p.Name == "@UserID").Value, Is.EqualTo(42));
        Assert.That(user.Single(p => p.Name == "@WebPageAclDisplay").Value, Is.EqualTo("Display"));
    });

    [Test]
    public void BuildWorkflowStepCountsQuery_Ignores_Step_Filter_Keeps_Others_And_Scope()
    {
        PublishingCalendarDay[] days = [Day(0)];

        string query = PublishingCalendarDataSource.BuildWorkflowStepCountsQuery(days, new([1], null, [7], [2]), Scope([], [5], []));

        Assert.Multiple(() =>
        {
            Assert.That(query, Does.Contain("AND ci.ContentItemContentTypeID IN (1)"));
            Assert.That(query, Does.Contain("AND lm.ContentItemLanguageMetadataContentLanguageID IN (2)"));
            Assert.That(query, Does.Contain("AND (ci.ContentItemChannelID IN (5))"));
            Assert.That(query, Does.Not.Contain("ContentWorkflowStepID IN (7)"));
            Assert.That(query, Does.Contain("GROUP BY DayKey, WorkflowStepID"));
        });
    }

    [Test]
    public void AccessScope_FromPermissions_Maps_Channel_Kinds()
    {
        var scope = PublishingCalendarAccessScope.FromPermissions(7,
        [
            (1, "Website", "View"),
            (2, "Website", "View"),
            (2, "Website", "ManagePermissions"),
            (3, "Website", "ManagePermissions"),
            (4, "Email", "View"),
            (5, "Headless", "View"),
            (6, "Email", "Create"),
            (8, "Commerce", "View"),
        ], [9, 9, 2]);

        Assert.Multiple(() =>
        {
            Assert.That(scope.IsAdministrator, Is.False);
            Assert.That(scope.UserId, Is.EqualTo(7));
            Assert.That(scope.ChannelIds, Is.EqualTo(new[] { 2, 3, 4, 5 }));
            Assert.That(scope.AclChannelIds, Is.EqualTo(new[] { 1 }));
            Assert.That(scope.WorkspaceIds, Is.EqualTo(new[] { 2, 9 }));
        });
    }

    private static PublishingCalendarAccessScope UpdateScope(int[] workspaceIds, int[] channelIds, int[] aclChannelIds) =>
        new(42, false, workspaceIds, channelIds, aclChannelIds, "Update");

    [Test]
    public void AccessScope_FromPermissions_Update_Needs_View_And_Update_On_Email_And_Headless()
    {
        var scope = PublishingCalendarAccessScope.FromPermissions(7,
        [
            (1, "Website", "View"),
            (3, "Website", "ManagePermissions"),
            (4, "Email", "View"),
            (4, "Email", "Update"),
            (5, "Headless", "View"),
            (6, "Email", "Update"),
            (10, "Headless", "Update"),
            (10, "Headless", "View"),
        ], [2], "Update");

        Assert.Multiple(() =>
        {
            Assert.That(scope.Permission, Is.EqualTo("Update"));
            // Email/headless: View and Update; website: ManagePermissions → all, View → page ACL
            Assert.That(scope.ChannelIds, Is.EqualTo(new[] { 3, 4, 10 }));
            Assert.That(scope.AclChannelIds, Is.EqualTo(new[] { 1 }));
            Assert.That(scope.WorkspaceIds, Is.EqualTo(new[] { 2 }));
        });
    }

    [Test]
    public void AccessScope_Page_Acl_Permissions_Follow_Kentico() => Assert.Multiple(() =>
    {
        Assert.That(Scope([], [], []).PageAclPermissions, Is.EqualTo(new[] { "Display" }));
        Assert.That(UpdateScope([], [], []).PageAclPermissions, Is.EqualTo(new[] { "Read", "Update" }));
        Assert.That((Scope([], [], []) with { Permission = "Read" }).PageAclPermissions, Is.EqualTo(new[] { "Read" }));
        Assert.That(PublishingCalendarAccessScope.AdministratorWith("Update").IsAdministrator, Is.True);
    });

    [Test]
    public void BuildVisibilityClause_Update_Scope_Needs_Page_Read_And_Update()
    {
        string clause = PublishingCalendarDataSource.BuildVisibilityClause(UpdateScope([4], [1], [2]));

        Assert.Multiple(() =>
        {
            Assert.That(clause, Does.StartWith(
                " AND ((ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN (4))"
                + " OR ci.ContentItemChannelID IN (1)"
                + " OR (ci.ContentItemChannelID IN (2) AND "
                + PublishingCalendarDataSource.BuildWebPageAclExists("Read")
                + " AND "
                + PublishingCalendarDataSource.BuildWebPageAclExists("Update")));
            Assert.That(clause, Does.Contain("= @WebPageAclRead"));
            Assert.That(clause, Does.Contain("= @WebPageAclUpdate"));
            Assert.That(clause, Does.Not.Contain("@WebPageAclDisplay"));
        });
    }

    [Test]
    public void BuildVisibilityClause_Update_Scope_Without_Permissions_Matches_Nothing() =>
        Assert.That(PublishingCalendarDataSource.BuildVisibilityClause(UpdateScope([], [], [])), Is.EqualTo(" AND 1 = 0"));

    [Test]
    public void WebPageAclParameterName_Rejects_Non_Letters() => Assert.Multiple(() =>
    {
        Assert.That(PublishingCalendarDataSource.WebPageAclParameterName("Update"), Is.EqualTo("@WebPageAclUpdate"));
        Assert.That(() => PublishingCalendarDataSource.WebPageAclParameterName("Update'--"), Throws.ArgumentException);
        Assert.That(() => PublishingCalendarDataSource.WebPageAclParameterName(""), Throws.ArgumentException);
    });

    [Test]
    public void BuildFilterClause_My_Review_Off_Ignores_Review_Scope()
    {
        var review = new PublishingCalendarReviewScope([5], UpdateScope([], [1], []));

        Assert.That(PublishingCalendarDataSource.BuildFilterClause(new(null, null, null), administrator, review), Is.Empty);
    }

    [Test]
    public void BuildFilterClause_My_Review_Steps_And_Update_Then_Visibility()
    {
        var review = new PublishingCalendarReviewScope([7, 3, 7], UpdateScope([], [1], [2]));

        string clause = PublishingCalendarDataSource.BuildFilterClause(
            new(null, null, null, OnlyAwaitingMyReview: true), Scope([], [1], [2]), review);

        Assert.Multiple(() =>
        {
            Assert.That(clause, Does.StartWith(
                " AND lm.ContentItemLanguageMetadataContentWorkflowStepID IN (7,3)"
                + PublishingCalendarDataSource.BuildVisibilityClause(review.UpdateScope)));
            Assert.That(clause, Does.EndWith(PublishingCalendarDataSource.BuildVisibilityClause(Scope([], [1], [2]))));
            Assert.That(clause, Does.Contain("@WebPageAclUpdate"));
            Assert.That(clause, Does.Contain("@WebPageAclDisplay"));
        });
    }

    [Test]
    public void BuildFilterClause_My_Review_Administrator_Only_Steps()
    {
        var review = new PublishingCalendarReviewScope([4], PublishingCalendarAccessScope.AdministratorWith("Update"));

        Assert.That(
            PublishingCalendarDataSource.BuildFilterClause(new(null, null, null, OnlyAwaitingMyReview: true), administrator, review),
            Is.EqualTo(" AND lm.ContentItemLanguageMetadataContentWorkflowStepID IN (4)"));
    }

    [Test]
    public void BuildFilterClause_My_Review_Matches_Nothing_Without_Steps_Or_Scope() => Assert.Multiple(() =>
    {
        var filters = new PublishingCalendarFilters(null, null, null, OnlyAwaitingMyReview: true);

        Assert.That(PublishingCalendarDataSource.BuildFilterClause(filters, administrator,
            new PublishingCalendarReviewScope([], PublishingCalendarAccessScope.AdministratorWith("Update"))), Is.EqualTo(" AND 1 = 0"));
        // Fails closed when the page did not compute a review scope
        Assert.That(PublishingCalendarDataSource.BuildFilterClause(filters, administrator), Is.EqualTo(" AND 1 = 0"));
    });

    [Test]
    public void BuildWorkflowStepCountsQuery_Follows_My_Review()
    {
        var review = new PublishingCalendarReviewScope([9], UpdateScope([3], [], []));

        string query = PublishingCalendarDataSource.BuildWorkflowStepCountsQuery(
            [Day(0)], new(null, null, [1], OnlyAwaitingMyReview: true), administrator, review);

        Assert.Multiple(() =>
        {
            Assert.That(query, Does.Contain("ContentWorkflowStepID IN (9)"));
            Assert.That(query, Does.Contain("ci.ContentItemWorkspaceID IN (3)"));
            Assert.That(query, Does.Not.Contain("ContentWorkflowStepID IN (1)"));
        });
    }

    [Test]
    public void CreateBaseParameters_Adds_Update_Scope_Parameters_Once() => Assert.Multiple(() =>
    {
        var review = new PublishingCalendarReviewScope([9], UpdateScope([], [], [2]));

        var parameters = PublishingCalendarDataSource.CreateBaseParameters([Day(0)], Scope([], [], [2]), review);

        Assert.That(parameters.Count(p => p.Name == "@UserID"), Is.EqualTo(1));
        Assert.That(parameters.Single(p => p.Name == "@WebPageAclDisplay").Value, Is.EqualTo("Display"));
        Assert.That(parameters.Single(p => p.Name == "@WebPageAclRead").Value, Is.EqualTo("Read"));
        Assert.That(parameters.Single(p => p.Name == "@WebPageAclUpdate").Value, Is.EqualTo("Update"));
    });

    [Test]
    public void EventStatus_All_Contains_Every_Status() => Assert.That(PublishingCalendarEventStatus.All, Is.EquivalentTo(new[]
        {
            "published", "scheduled-publish", "scheduled-unpublish", "in-workflow", "draft", "unpublished"
        }));
}
