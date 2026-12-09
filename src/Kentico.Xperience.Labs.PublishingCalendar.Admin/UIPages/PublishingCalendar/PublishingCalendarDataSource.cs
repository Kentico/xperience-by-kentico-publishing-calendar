using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;

using CMS.ContentEngine;
using CMS.ContentWorkflowEngine;
using CMS.DataEngine;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.UIPages;
using Kentico.Xperience.Admin.DigitalMarketing.UIPages;
using Kentico.Xperience.Admin.Headless.UIPages;
using Kentico.Xperience.Admin.Websites.UIPages;

namespace Kentico.Xperience.Labs.PublishingCalendar.Admin;

/// <summary>
/// SQL queries behind the publishing calendar. Xperience stores date/time values in the server's
/// time zone, so client day boundaries (instants) are converted to server local time for querying and
/// results are returned with the server offset.
/// </summary>
internal class PublishingCalendarDataSource(IPageLinkGenerator pageLinkGenerator)
{
    /// <summary>Published items returned per day before the client has to page ("load more").</summary>
    public const int PUBLISHED_ITEMS_PER_DAY = 10;
    /// <summary>Safety cap for all other statuses per day.</summary>
    public const int ITEMS_PER_DAY_CAP = 200;
    public const int DAY_ITEMS_PAGE_SIZE = 50;
    internal const int MAX_DAYS = 62;
    /// <summary>Max IDs per filter. Inlined into SQL, so bounded to keep query text and plan compile small.</summary>
    internal const int MAX_FILTER_IDS = 1000;
    /// <summary>Longest client day: 24h plus DST shifts.</summary>
    internal static readonly TimeSpan MaxDayLength = TimeSpan.FromHours(26);
    /// <summary>Earliest and latest day boundary accepted; keeps local time conversion and SQL datetime in range.</summary>
    internal static readonly DateTimeOffset MinDate = new(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);
    internal static readonly DateTimeOffset MaxDate = new(9000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly IPageLinkGenerator pageLinkGenerator = pageLinkGenerator;

    /// <summary>
    /// Every calendar entry for a metadata row: the activity (or scheduled publish) entry and the scheduled
    /// unpublish entry, bucketed into the requested client days and filtered by content type / channel + workspace / workflow step / language / lock
    /// and the user's access scope (<see cref="BuildVisibilityClause"/>).
    /// </summary>
    private const string EVENTS_CTE = """
        Days AS (
            SELECT DayKey, DayStart, DayEnd FROM (VALUES {0}) d(DayKey, DayStart, DayEnd)
        ),
        Events AS (
            SELECT
                lm.ContentItemLanguageMetadataID AS MetadataID,
                e.EventDate,
                e.Status,
                d.DayKey,
                lm.ContentItemLanguageMetadataContentWorkflowStepID AS WorkflowStepID
            FROM CMS_ContentItemLanguageMetadata lm
            INNER JOIN CMS_ContentItem ci
                ON lm.ContentItemLanguageMetadataContentItemID = ci.ContentItemID
            LEFT JOIN CMS_ContentWorkflowStep wfs
                ON wfs.ContentWorkflowStepID = lm.ContentItemLanguageMetadataContentWorkflowStepID
            CROSS APPLY (VALUES
                (
                    COALESCE(lm.ContentItemLanguageMetadataScheduledPublishWhen, lm.ContentItemLanguageMetadataModifiedWhen),
                    CASE
                        WHEN lm.ContentItemLanguageMetadataScheduledPublishWhen IS NOT NULL THEN 'scheduled-publish'
                        WHEN lm.ContentItemLanguageMetadataLatestVersionStatus = @PublishedVersion THEN 'published'
                        WHEN lm.ContentItemLanguageMetadataLatestVersionStatus = @UnpublishedVersion THEN 'unpublished'
                        WHEN wfs.ContentWorkflowStepType = @CustomWorkflowStep THEN 'in-workflow'
                        ELSE 'draft'
                    END
                ),
                (lm.ContentItemLanguageMetadataScheduledUnpublishWhen, 'scheduled-unpublish')
            ) e(EventDate, Status)
            INNER JOIN Days d
                ON e.EventDate >= d.DayStart AND e.EventDate < d.DayEnd
            WHERE e.EventDate >= @RangeStart AND e.EventDate < @RangeEnd
            {1}
        )
        """;

    /// <summary>
    /// The item is a web page whose effective ACL (<c>CMS_WebPageAclMapping</c> holds the flattened inheritance) grants
    /// one of the user's roles the permission in parameter <c>{0}</c>. Copy of Kentico's internal
    /// <c>ContentItemAclPermissionsEvaluator</c> query. Use <see cref="BuildWebPageAclExists"/>.
    /// </summary>
    internal const string WEB_PAGE_ACL_EXISTS = """
        EXISTS (
            SELECT 1
            FROM CMS_WebPageItem aclp
            INNER JOIN CMS_WebPageAclMapping aclm
                ON aclm.WebPageAclMappingWebPageItemID = aclp.WebPageItemID
            INNER JOIN CMS_WebPageAclRole aclr
                ON aclr.WebPageAclRoleWebPageAclID = aclm.WebPageAclMappingWebPageAclID
            INNER JOIN CMS_UserRole aclur
                ON aclur.RoleID = aclr.WebPageAclRoleRoleID AND aclur.UserID = @UserID
            INNER JOIN CMS_WebPageAclRolePermission aclrp
                ON aclrp.WebPageAclRolePermissionWebPageAclRoleID = aclr.WebPageAclRoleID
                AND aclrp.WebPageAclRolePermissionPermissionName = {0}
            WHERE aclp.WebPageItemContentItemID = ci.ContentItemID)
        """;

    private const string DETAIL_COLUMNS = """
            lm.ContentItemLanguageMetadataID,
            lm.ContentItemLanguageMetadataDisplayName,
            c.ClassDisplayName,
            c.ClassContentTypeType,
            c.ClassIconClass,
            lm.ContentItemLanguageMetadataModifiedWhen,
            lm.ContentItemLanguageMetadataLatestVersionStatus,
            ws.ContentWorkflowStepDisplayName,
            ws.ContentWorkflowStepIconClass,
            w.ContentWorkflowDisplayName,
            lm.ContentItemLanguageMetadataScheduledPublishWhen,
            lm.ContentItemLanguageMetadataScheduledUnpublishWhen,
            u.UserName,
            u.FirstName,
            u.LastName,
            ci.ContentItemID,
            ci.ContentItemWorkspaceID,
            wsp.WorkspaceDisplayName,
            ch.ChannelDisplayName,
            ch.ChannelType,
            cl.ContentLanguageName,
            cl.ContentLanguageDisplayName,
            wc.WebsiteChannelID,
            wp.WebPageItemID,
            hc.HeadlessChannelID,
            hi.HeadlessItemID,
            ec.EmailChannelID,
            econf.EmailConfigurationID
        """;

    private const string DETAIL_JOINS = """
        INNER JOIN CMS_ContentItemLanguageMetadata lm
            ON lm.ContentItemLanguageMetadataID = r.MetadataID
        INNER JOIN CMS_ContentItem ci
            ON lm.ContentItemLanguageMetadataContentItemID = ci.ContentItemID
        INNER JOIN CMS_Class c
            ON ci.ContentItemContentTypeID = c.ClassID
        INNER JOIN CMS_ContentLanguage cl
            ON cl.ContentLanguageID = lm.ContentItemLanguageMetadataContentLanguageID
        LEFT JOIN CMS_User u
            ON u.UserID = lm.ContentItemLanguageMetadataModifiedByUserID
        LEFT JOIN CMS_Workspace wsp
            ON wsp.WorkspaceID = ci.ContentItemWorkspaceID
        LEFT JOIN CMS_Channel ch
            ON ch.ChannelID = ci.ContentItemChannelID
        LEFT JOIN CMS_ContentWorkflowStep ws
            ON ws.ContentWorkflowStepID = lm.ContentItemLanguageMetadataContentWorkflowStepID
        LEFT JOIN CMS_ContentWorkflow w
            ON ws.ContentWorkflowStepWorkflowID = w.ContentWorkflowID
        LEFT JOIN CMS_WebsiteChannel wc
            ON wc.WebsiteChannelChannelID = ci.ContentItemChannelID
        LEFT JOIN CMS_WebPageItem wp
            ON wp.WebPageItemContentItemID = ci.ContentItemID
        LEFT JOIN CMS_HeadlessChannel hc
            ON hc.HeadlessChannelChannelID = ci.ContentItemChannelID
        LEFT JOIN CMS_HeadlessItem hi
            ON hi.HeadlessItemContentItemID = ci.ContentItemID
        LEFT JOIN EmailLibrary_EmailChannel ec
            ON ec.EmailChannelChannelID = ci.ContentItemChannelID
        LEFT JOIN EmailLibrary_EmailConfiguration econf
            ON econf.EmailConfigurationContentItemID = ci.ContentItemID
        """;

    /// <summary>
    /// Per day/status counts for all requested days plus the first items of each day/status group
    /// (<see cref="PUBLISHED_ITEMS_PER_DAY"/> for published, <see cref="ITEMS_PER_DAY_CAP"/> otherwise),
    /// plus per day workflow step counts (<see cref="BuildWorkflowStepCountsQuery"/>).
    /// </summary>
    public async Task<PublishingCalendarResult> LoadCalendar(LoadCalendarParams commandParams, PublishingCalendarAccessScope scope, PublishingCalendarReviewScope? review, CancellationToken cancellationToken)
    {
        var days = ValidateDays(commandParams.Days);
        if (days.Length == 0 || !AreFiltersValid(commandParams.Filters))
        {
            return new([], [], []);
        }

        var parameters = CreateBaseParameters(days, scope, review);
        parameters.Add("@PublishedCap", PUBLISHED_ITEMS_PER_DAY);
        parameters.Add("@Cap", ITEMS_PER_DAY_CAP);

        string query = $"""
            WITH {BuildEventsCte(days, commandParams.Filters, scope, review)},
            Ranked AS (
                SELECT
                    MetadataID, EventDate, Status, DayKey,
                    ROW_NUMBER() OVER (PARTITION BY DayKey, Status ORDER BY EventDate, MetadataID) AS RowNumber,
                    COUNT(*) OVER (PARTITION BY DayKey, Status) AS GroupTotal
                FROM Events
            )
            SELECT
                r.DayKey, r.Status, r.EventDate, r.GroupTotal,
                {DETAIL_COLUMNS}
            FROM Ranked r
            {DETAIL_JOINS}
            WHERE r.RowNumber <= CASE WHEN r.Status = 'published' THEN @PublishedCap ELSE @Cap END
            ORDER BY r.EventDate, r.MetadataID;
            {BuildWorkflowStepCountsQuery(days, commandParams.Filters, scope, review)}
            """;

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(query, parameters, QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        var items = new List<PublishingCalendarEvent>();
        var counts = new Dictionary<(string Day, string Status), int>();

        while (await reader.ReadAsync(cancellationToken))
        {
            var item = ReadEvent(reader);
            items.Add(item);
            counts[(item.Day, item.Status)] = reader.GetInt32("GroupTotal");
        }

        var stepCounts = new List<PublishingCalendarWorkflowStepCount>();
        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            stepCounts.Add(new(reader.GetString("DayKey"), reader.GetInt32("WorkflowStepID"), reader.GetInt32("ItemCount")));
        }

        return new(
            [.. counts.Select(c => new PublishingCalendarDayStatusCount(c.Key.Day, c.Key.Status, c.Value))],
            [.. items.DistinctBy(e => e.Id)],
            stepCounts);
    }

    /// <summary>
    /// Calendar entries per day and workflow step: same days, access scope, and filters as the calendar, except the
    /// workflow step filter itself, so each step shows how many entries selecting it would add (like the status totals).
    /// </summary>
    internal static string BuildWorkflowStepCountsQuery(PublishingCalendarDay[] days, PublishingCalendarFilters? filters, PublishingCalendarAccessScope scope, PublishingCalendarReviewScope? review = null) => $"""
        WITH {BuildEventsCte(days, filters is null ? null : filters with { WorkflowStepIds = null }, scope, review)}
        SELECT DayKey, WorkflowStepID, COUNT(*) AS ItemCount
        FROM Events
        WHERE WorkflowStepID IS NOT NULL
        GROUP BY DayKey, WorkflowStepID
        """;

    /// <summary>
    /// A page of items for one day and status, ordered like <see cref="LoadCalendar"/>.
    /// </summary>
    public async Task<PublishingCalendarDayItemsResult> LoadDayItems(LoadDayItemsParams commandParams, PublishingCalendarAccessScope scope, PublishingCalendarReviewScope? review, CancellationToken cancellationToken)
    {
        var days = ValidateDays([commandParams.Day]);
        if (days.Length == 0
            || !PublishingCalendarEventStatus.All.Contains(commandParams.Status)
            || !AreFiltersValid(commandParams.Filters))
        {
            return new(0, []);
        }

        var parameters = CreateBaseParameters(days, scope, review);
        parameters.Add("@Status", commandParams.Status);
        parameters.Add("@Skip", Math.Max(0, commandParams.Skip));
        parameters.Add("@Take", Math.Clamp(commandParams.Take, 1, ITEMS_PER_DAY_CAP));

        string query = $"""
            WITH {BuildEventsCte(days, commandParams.Filters, scope, review)},
            Ranked AS (
                SELECT MetadataID, EventDate, Status, DayKey, COUNT(*) OVER () AS GroupTotal
                FROM Events
                WHERE Status = @Status
                ORDER BY EventDate, MetadataID
                OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY
            )
            SELECT
                r.DayKey, r.Status, r.EventDate, r.GroupTotal,
                {DETAIL_COLUMNS}
            FROM Ranked r
            {DETAIL_JOINS}
            ORDER BY r.EventDate, r.MetadataID
            """;

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(query, parameters, QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        var items = new List<PublishingCalendarEvent>();
        int total = 0;
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(ReadEvent(reader));
            total = reader.GetInt32("GroupTotal");
        }

        return new(total, [.. items.DistinctBy(e => e.Id)]);
    }

    /// <summary>Content types that have at least one content item the user can see.</summary>
    public static async Task<IReadOnlyList<PublishingCalendarContentTypeOption>> LoadContentTypeOptions(PublishingCalendarAccessScope scope, CancellationToken cancellationToken)
    {
        string query = $"""
            SELECT c.ClassID, c.ClassDisplayName, c.ClassIconClass
            FROM CMS_Class c
            WHERE EXISTS (
                SELECT 1 FROM CMS_ContentItem ci
                WHERE ci.ContentItemContentTypeID = c.ClassID{BuildVisibilityClause(scope)})
            ORDER BY c.ClassDisplayName
            """;

        var parameters = new QueryDataParameters();
        AddScopeParameters(parameters, scope);

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(query, parameters, QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        var options = new List<PublishingCalendarContentTypeOption>();
        while (await reader.ReadAsync(cancellationToken))
        {
            options.Add(new(
                reader.GetInt32("ClassID"),
                reader.GetString("ClassDisplayName"),
                GetStringOrEmpty(reader, "ClassIconClass")));
        }

        return options;
    }

    /// <summary>
    /// Channels the user can see items of, plus the content hub (reusable items) pseudo channel when the user can view
    /// at least one workspace.
    /// </summary>
    public static async Task<IReadOnlyList<PublishingCalendarChannelOption>> LoadChannelOptions(PublishingCalendarAccessScope scope, CancellationToken cancellationToken)
    {
        var options = new List<PublishingCalendarChannelOption>();
        if (scope.IsAdministrator || scope.WorkspaceIds.Count > 0)
        {
            options.Add(new(PublishingCalendarChannelOption.CONTENT_HUB_CHANNEL_ID, "Content hub (reusable)", ""));
        }

        string query = $"""
            SELECT ChannelID, ChannelDisplayName, ChannelType
            FROM CMS_Channel
            {BuildChannelOptionsWhere(scope)}
            ORDER BY ChannelDisplayName
            """;

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(query, [], QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            options.Add(new(
                reader.GetInt32("ChannelID"),
                reader.GetString("ChannelDisplayName"),
                GetStringOrEmpty(reader, "ChannelType")));
        }

        return options;
    }

    /// <summary>Workspaces the user can view (administrators: all), by display name.</summary>
    public static async Task<IReadOnlyList<PublishingCalendarWorkspaceOption>> LoadWorkspaceOptions(PublishingCalendarAccessScope scope, CancellationToken cancellationToken)
    {
        string query = $"""
            SELECT WorkspaceID, WorkspaceDisplayName
            FROM CMS_Workspace
            {BuildWorkspaceOptionsWhere(scope)}
            ORDER BY WorkspaceDisplayName
            """;

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(query, [], QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        var options = new List<PublishingCalendarWorkspaceOption>();
        while (await reader.ReadAsync(cancellationToken))
        {
            options.Add(new(reader.GetInt32("WorkspaceID"), reader.GetString("WorkspaceDisplayName")));
        }

        return options;
    }

    /// <summary>Content languages, default language first.</summary>
    public static async Task<IReadOnlyList<PublishingCalendarLanguageOption>> LoadLanguageOptions(CancellationToken cancellationToken)
    {
        const string query = """
            SELECT ContentLanguageID, ContentLanguageName, ContentLanguageDisplayName, ContentLanguageFlagIconName, ContentLanguageIsDefault
            FROM CMS_ContentLanguage
            ORDER BY ContentLanguageIsDefault DESC, ContentLanguageDisplayName
            """;

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(query, [], QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        var options = new List<PublishingCalendarLanguageOption>();
        while (await reader.ReadAsync(cancellationToken))
        {
            options.Add(new(
                reader.GetInt32("ContentLanguageID"),
                reader.GetString("ContentLanguageName"),
                GetStringOrEmpty(reader, "ContentLanguageDisplayName"),
                GetStringOrEmpty(reader, "ContentLanguageFlagIconName"),
                reader.GetBoolean("ContentLanguageIsDefault")));
        }

        return options;
    }

    /// <summary>
    /// Workflows with their steps (step order). Final steps are only listed when a variant the user can see is in them;
    /// workflows without listed steps are omitted. Counts come per request with <see cref="LoadCalendar"/>.
    /// Non-administrators only get workflows that apply to a content type in <paramref name="visibleContentTypeIds"/>
    /// (the user's content type options), so workflow names don't leak and no extra item scan is needed.
    /// </summary>
    public static async Task<IReadOnlyList<PublishingCalendarWorkflowOption>> LoadWorkflowOptions(
        PublishingCalendarAccessScope scope,
        IEnumerable<int> visibleContentTypeIds,
        CancellationToken cancellationToken)
    {
        string query = BuildWorkflowOptionsQuery(scope, visibleContentTypeIds);

        var parameters = new QueryDataParameters
        {
            { "@FinalWorkflowStep", (int)ContentWorkflowStepType.SystemFinal },
        };
        AddScopeParameters(parameters, scope);

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(query, parameters, QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        var workflows = new List<(int Id, string Name, List<PublishingCalendarWorkflowStepOption> Steps)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            int workflowId = reader.GetInt32("ContentWorkflowID");
            if (workflows.Count == 0 || workflows[^1].Id != workflowId)
            {
                workflows.Add((workflowId, reader.GetString("ContentWorkflowDisplayName"), []));
            }

            workflows[^1].Steps.Add(new(
                reader.GetInt32("ContentWorkflowStepID"),
                GetStringOrEmpty(reader, "ContentWorkflowStepDisplayName"),
                GetStringOrEmpty(reader, "ContentWorkflowStepIconClass")));
        }

        return [.. workflows.Select(w => new PublishingCalendarWorkflowOption(w.Id, w.Name, w.Steps))];
    }

    internal static string BuildWorkflowOptionsQuery(PublishingCalendarAccessScope scope, IEnumerable<int> visibleContentTypeIds) => $"""
            SELECT
                w.ContentWorkflowID,
                w.ContentWorkflowDisplayName,
                s.ContentWorkflowStepID,
                s.ContentWorkflowStepDisplayName,
                s.ContentWorkflowStepIconClass
            FROM CMS_ContentWorkflow w
            INNER JOIN CMS_ContentWorkflowStep s
                ON s.ContentWorkflowStepWorkflowID = w.ContentWorkflowID
            WHERE (s.ContentWorkflowStepType <> @FinalWorkflowStep OR EXISTS (
                SELECT 1
                FROM CMS_ContentItemLanguageMetadata lm
                INNER JOIN CMS_ContentItem ci
                    ON lm.ContentItemLanguageMetadataContentItemID = ci.ContentItemID
                WHERE lm.ContentItemLanguageMetadataContentWorkflowStepID = s.ContentWorkflowStepID{BuildVisibilityClause(scope)})){BuildWorkflowContentTypeClause(scope, visibleContentTypeIds)}
            ORDER BY w.ContentWorkflowDisplayName, w.ContentWorkflowID, s.ContentWorkflowStepOrder
            """;

    /// <summary>Administrators: none. Others: the workflow applies to one of the visible content types; none → <c>1 = 0</c>.</summary>
    internal static string BuildWorkflowContentTypeClause(PublishingCalendarAccessScope scope, IEnumerable<int> visibleContentTypeIds)
    {
        if (scope.IsAdministrator)
        {
            return "";
        }

        int[] ids = [.. visibleContentTypeIds.Distinct()];

        return ids.Length == 0
            ? " AND 1 = 0"
            : $"""

                AND EXISTS (
                    SELECT 1
                    FROM CMS_ContentWorkflowContentType wct
                    WHERE wct.ContentWorkflowContentTypeContentWorkflowID = w.ContentWorkflowID
                        AND wct.ContentWorkflowContentTypeContentTypeID IN ({JoinIds(ids)}))
            """;
    }

    /// <summary>
    /// Client days the queries accept: non-null, keyed <c>yyyy-MM-dd</c> (keys are echoed in every row, so no
    /// free-form strings), at most <see cref="MaxDayLength"/> long, within <see cref="MinDate"/>..<see cref="MaxDate"/>,
    /// unique keys, at most <see cref="MAX_DAYS"/>.
    /// Returns no days when the whole range is longer than <see cref="MAX_DAYS"/> days, so one request
    /// can't make the queries scan far more than a calendar view needs.
    /// </summary>
    internal static PublishingCalendarDay[] ValidateDays(IEnumerable<PublishingCalendarDay?>? days)
    {
        PublishingCalendarDay[] valid = [.. (days ?? [])
            .OfType<PublishingCalendarDay>()
            .Where(d => IsDayKey(d.Key)
                && d.Start >= MinDate
                && d.End <= MaxDate
                && d.End > d.Start
                && d.End - d.Start <= MaxDayLength)
            .DistinctBy(d => d.Key)
            .Take(MAX_DAYS)];

        if (valid.Length == 0 || valid.Max(d => d.End) - valid.Min(d => d.Start) > TimeSpan.FromDays(MAX_DAYS) + MaxDayLength)
        {
            return [];
        }

        return valid;
    }

    private static bool IsDayKey(string? key) =>
        key is { Length: 10 } && DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>Each filter list is at most <see cref="MAX_FILTER_IDS"/> IDs.</summary>
    internal static bool AreFiltersValid(PublishingCalendarFilters? filters) =>
        filters is null
        || new[] { filters.ContentTypeIds, filters.ChannelIds, filters.WorkflowStepIds, filters.LanguageIds, filters.WorkspaceIds }
            .All(ids => ids is null || ids.Length <= MAX_FILTER_IDS);

    internal static QueryDataParameters CreateBaseParameters(PublishingCalendarDay[] days, PublishingCalendarAccessScope scope, PublishingCalendarReviewScope? review = null)
    {
        var parameters = new QueryDataParameters
        {
            { "@PublishedVersion", (int)VersionStatus.Published },
            { "@UnpublishedVersion", (int)VersionStatus.Unpublished },
            { "@CustomWorkflowStep", (int)ContentWorkflowStepType.Custom },
            { "@RangeStart", days.Min(d => d.Start).LocalDateTime },
            { "@RangeEnd", days.Max(d => d.End).LocalDateTime },
        };

        for (int i = 0; i < days.Length; i++)
        {
            parameters.Add($"@DayKey{i}", days[i].Key);
            parameters.Add($"@DayStart{i}", days[i].Start.LocalDateTime);
            parameters.Add($"@DayEnd{i}", days[i].End.LocalDateTime);
        }

        AddScopeParameters(parameters, scope);
        if (review is not null)
        {
            AddScopeParameters(parameters, review.UpdateScope);
        }

        return parameters;
    }

    /// <summary>
    /// Parameters <see cref="BuildVisibilityClause"/> uses: <c>@UserID</c> and one per page ACL permission
    /// (<see cref="WebPageAclParameterName"/>); none for administrators. Safe to call for several scopes of the same user.
    /// </summary>
    internal static void AddScopeParameters(QueryDataParameters parameters, PublishingCalendarAccessScope scope)
    {
        if (scope.IsAdministrator)
        {
            return;
        }

        AddOnce(parameters, "@UserID", scope.UserId);
        foreach (string permission in scope.PageAclPermissions)
        {
            AddOnce(parameters, WebPageAclParameterName(permission), permission);
        }
    }

    private static void AddOnce(QueryDataParameters parameters, string name, object value)
    {
        if (!parameters.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            parameters.Add(name, value);
        }
    }

    /// <summary>Parameter holding a page ACL permission name, e.g. <c>@WebPageAclDisplay</c>. Permission names are letters only.</summary>
    internal static string WebPageAclParameterName(string permission) =>
        !string.IsNullOrEmpty(permission) && permission.All(char.IsAsciiLetter)
            ? $"@WebPageAcl{permission}"
            : throw new ArgumentException($"Unexpected page permission name '{permission}'.", nameof(permission));

    /// <summary>The item is a web page whose effective ACL grants one of the user's roles <paramref name="permission"/>.</summary>
    internal static string BuildWebPageAclExists(string permission) =>
        string.Format(CultureInfo.InvariantCulture, WEB_PAGE_ACL_EXISTS, WebPageAclParameterName(permission));

    internal static string BuildEventsCte(PublishingCalendarDay[] days, PublishingCalendarFilters? filters, PublishingCalendarAccessScope scope, PublishingCalendarReviewScope? review = null)
    {
        string values = string.Join(", ", days.Select((_, i) => $"(@DayKey{i}, @DayStart{i}, @DayEnd{i})"));

        return string.Format(CultureInfo.InvariantCulture, EVENTS_CTE, values, BuildFilterClause(filters, scope, review));
    }

    /// <summary>
    /// Items the user holds the scope's permission for (see <see cref="PublishingCalendarAccessScope"/>): <c>View</c> for what
    /// the calendar shows, <c>Update</c> for "Waiting on my review". Uses only the <c>ci</c> (CMS_ContentItem) alias.
    /// Empty for administrators; <c>1 = 0</c> when nothing is permitted (never <c>IN ()</c>).
    /// IDs are integers, so inlining them is injection safe; the user ID and page permission names are parameters.
    /// </summary>
    internal static string BuildVisibilityClause(PublishingCalendarAccessScope scope)
    {
        if (scope.IsAdministrator)
        {
            return "";
        }

        var conditions = new List<string>();
        if (scope.WorkspaceIds.Count > 0)
        {
            conditions.Add($"(ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN ({JoinIds(scope.WorkspaceIds)}))");
        }
        if (scope.ChannelIds.Count > 0)
        {
            conditions.Add($"ci.ContentItemChannelID IN ({JoinIds(scope.ChannelIds)})");
        }
        if (scope.AclChannelIds.Count > 0)
        {
            string acl = string.Join(" AND ", scope.PageAclPermissions.Select(BuildWebPageAclExists));
            conditions.Add($"(ci.ContentItemChannelID IN ({JoinIds(scope.AclChannelIds)}) AND {acl})");
        }

        return conditions.Count == 0 ? " AND 1 = 0" : $" AND ({string.Join(" OR ", conditions)})";
    }

    /// <summary>
    /// "Waiting on my review": the variant is in a step the user can work in, and the user holds content <c>Update</c>
    /// (<see cref="PublishingCalendarReviewScope"/>). No steps, or no review scope, matches nothing.
    /// </summary>
    internal static string BuildReviewClause(PublishingCalendarReviewScope? review) =>
        review is null || review.StepIds.Count == 0
            ? " AND 1 = 0"
            : $" AND lm.ContentItemLanguageMetadataContentWorkflowStepID IN ({JoinIds(review.StepIds)}){BuildVisibilityClause(review.UpdateScope)}";

    /// <summary>Channel options filter: none for administrators, else the channels the user can see items of.</summary>
    internal static string BuildChannelOptionsWhere(PublishingCalendarAccessScope scope)
    {
        if (scope.IsAdministrator)
        {
            return "";
        }

        int[] channelIds = [.. scope.VisibleChannelIds];

        return channelIds.Length == 0 ? "WHERE 1 = 0" : $"WHERE ChannelID IN ({JoinIds(channelIds)})";
    }

    /// <summary>Workspace options filter: none for administrators, else the workspaces with Content hub <c>View</c>.</summary>
    internal static string BuildWorkspaceOptionsWhere(PublishingCalendarAccessScope scope)
    {
        if (scope.IsAdministrator)
        {
            return "";
        }

        return scope.WorkspaceIds.Count == 0 ? "WHERE 1 = 0" : $"WHERE WorkspaceID IN ({JoinIds(scope.WorkspaceIds)})";
    }

    /// <summary>
    /// Filters as the query applies them: <c>LockedOnly</c> is dropped when content locking is off
    /// (Xperience then treats every item as unlocked).
    /// </summary>
    internal static PublishingCalendarFilters? ApplyContentLocking(PublishingCalendarFilters? filters, bool contentLockingEnabled) =>
        contentLockingEnabled || filters is null || !filters.LockedOnly ? filters : filters with { LockedOnly = false };

    /// <summary>
    /// OR within a filter, AND across filters, then the access scope (<see cref="BuildVisibilityClause"/>).
    /// Workspace IDs join the channel filter's OR group (content hub items only). <c>OnlyAwaitingMyReview</c> adds
    /// <see cref="BuildReviewClause"/> for <paramref name="review"/>. IDs are integers, so inlining them is injection safe.
    /// </summary>
    internal static string BuildFilterClause(PublishingCalendarFilters? filters, PublishingCalendarAccessScope scope, PublishingCalendarReviewScope? review = null)
    {
        var clause = new StringBuilder();

        int[] contentTypeIds = filters?.ContentTypeIds ?? [];
        if (contentTypeIds.Length > 0)
        {
            clause.Append(CultureInfo.InvariantCulture, $" AND ci.ContentItemContentTypeID IN ({JoinIds(contentTypeIds)})");
        }

        // Channels and workspaces are one filter: (selected channels) OR (content hub AND workspace IN selected)
        int[] channelIds = filters?.ChannelIds ?? [];
        int[] workspaceIds = filters?.WorkspaceIds ?? [];
        if (channelIds.Length > 0 || workspaceIds.Length > 0)
        {
            var conditions = new List<string>();
            int[] realChannelIds = [.. channelIds.Where(id => id != PublishingCalendarChannelOption.CONTENT_HUB_CHANNEL_ID)];
            if (realChannelIds.Length > 0)
            {
                conditions.Add($"ci.ContentItemChannelID IN ({JoinIds(realChannelIds)})");
            }
            if (channelIds.Contains(PublishingCalendarChannelOption.CONTENT_HUB_CHANNEL_ID))
            {
                conditions.Add("ci.ContentItemChannelID IS NULL");
            }
            else if (workspaceIds.Length > 0)
            {
                conditions.Add($"(ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN ({JoinIds(workspaceIds)}))");
            }
            clause.Append(CultureInfo.InvariantCulture, $" AND ({string.Join(" OR ", conditions)})");
        }

        int[] workflowStepIds = filters?.WorkflowStepIds ?? [];
        if (workflowStepIds.Length > 0)
        {
            clause.Append(CultureInfo.InvariantCulture, $" AND lm.ContentItemLanguageMetadataContentWorkflowStepID IN ({JoinIds(workflowStepIds)})");
        }

        int[] languageIds = filters?.LanguageIds ?? [];
        if (languageIds.Length > 0)
        {
            clause.Append(CultureInfo.InvariantCulture, $" AND lm.ContentItemLanguageMetadataContentLanguageID IN ({JoinIds(languageIds)})");
        }

        if (filters?.LockedOnly == true)
        {
            clause.Append(" AND lm.ContentItemLanguageMetadataLockedByUserID IS NOT NULL");
        }

        if (filters?.OnlyAwaitingMyReview == true)
        {
            clause.Append(BuildReviewClause(review));
        }

        clause.Append(BuildVisibilityClause(scope));

        return clause.ToString();
    }

    private static string JoinIds(IEnumerable<int> ids) =>
        string.Join(",", ids.Distinct().Select(id => id.ToString(CultureInfo.InvariantCulture)));

    private PublishingCalendarEvent ReadEvent(DbDataReader reader)
    {
        int metadataId = reader.GetInt32("ContentItemLanguageMetadataID");
        string status = reader.GetString("Status");
        string contentTypeType = GetStringOrEmpty(reader, "ClassContentTypeType");
        string languageName = reader.GetString("ContentLanguageName");
        var versionStatus = (VersionStatus)reader.GetInt32("ContentItemLanguageMetadataLatestVersionStatus");

        string editUrl = BuildEditUrl(
            contentTypeType,
            reader.GetInt32("ContentItemID"), GetInt32OrZero(reader, "ContentItemWorkspaceID"), languageName,
            GetInt32OrZero(reader, "WebsiteChannelID"), GetInt32OrZero(reader, "WebPageItemID"),
            GetInt32OrZero(reader, "HeadlessChannelID"), GetInt32OrZero(reader, "HeadlessItemID"),
            GetInt32OrZero(reader, "EmailChannelID"), GetInt32OrZero(reader, "EmailConfigurationID"));

        return new(
            Id: $"{metadataId}-{status}",
            Day: reader.GetString("DayKey"),
            Title: reader.GetString("ContentItemLanguageMetadataDisplayName"),
            Date: ToServerOffset(reader.GetDateTime("EventDate")),
            Status: status,
            VersionStatus: versionStatus.ToString(),
            ContentType: reader.GetString("ClassDisplayName"),
            ContentTypeType: contentTypeType,
            ContentTypeIcon: GetStringOrEmpty(reader, "ClassIconClass"),
            ChannelName: GetStringOrEmpty(reader, "ChannelDisplayName"),
            ChannelType: GetStringOrEmpty(reader, "ChannelType"),
            WorkspaceName: GetStringOrEmpty(reader, "WorkspaceDisplayName"),
            LanguageName: languageName,
            LanguageDisplayName: GetStringOrEmpty(reader, "ContentLanguageDisplayName"),
            WorkflowName: GetStringOrEmpty(reader, "ContentWorkflowDisplayName"),
            WorkflowStepName: GetStringOrEmpty(reader, "ContentWorkflowStepDisplayName"),
            WorkflowStepIcon: GetStringOrEmpty(reader, "ContentWorkflowStepIconClass"),
            ScheduledPublishWhen: GetDateTimeOrNull(reader, "ContentItemLanguageMetadataScheduledPublishWhen"),
            ScheduledUnpublishWhen: GetDateTimeOrNull(reader, "ContentItemLanguageMetadataScheduledUnpublishWhen"),
            ModifiedWhen: ToServerOffset(reader.GetDateTime("ContentItemLanguageMetadataModifiedWhen")),
            ModifiedBy: FormatUserName(
                GetStringOrEmpty(reader, "FirstName"),
                GetStringOrEmpty(reader, "LastName"),
                GetStringOrEmpty(reader, "UserName")),
            EditUrl: editUrl);
    }

    /// <summary>Database values are server local time; attach the server offset so the browser can convert.</summary>
    internal static DateTimeOffset ToServerOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Local));

    internal static string FormatUserName(string firstName, string lastName, string userName)
    {
        string fullName = $"{firstName} {lastName}".Trim();

        return string.IsNullOrWhiteSpace(fullName) ? userName : fullName;
    }

    private static string GetStringOrEmpty(DbDataReader reader, string column) =>
        reader.IsDBNull(column) ? "" : reader.GetString(column);

    private static int GetInt32OrZero(DbDataReader reader, string column) =>
        reader.IsDBNull(column) ? 0 : reader.GetInt32(column);

    private static DateTimeOffset? GetDateTimeOrNull(DbDataReader reader, string column) =>
        reader.IsDBNull(column) ? null : ToServerOffset(reader.GetDateTime(column));

    private string BuildEditUrl(
        string contentTypeType,
        int contentItemId, int workspaceId, string languageName,
        int websiteChannelId, int webPageItemId,
        int headlessChannelId, int headlessItemId,
        int emailChannelId, int emailConfigId)
    {
        string path = contentTypeType switch
        {
            "Website" when websiteChannelId > 0 && webPageItemId > 0 =>
                pageLinkGenerator.GetPath<ContentTab>(new PageParameterValues
                {
                    { typeof(WebPageLayout), $"{languageName}_{webPageItemId}" },
                    { typeof(WebPagesApplication), $"webpages-{websiteChannelId}" },
                }),
            "Email" when emailChannelId > 0 && emailConfigId > 0 =>
                pageLinkGenerator.GetPath<EmailContentTab>(new PageParameterValues
                {
                    { typeof(EmailEditLayout), emailConfigId },
                    { typeof(EmailChannelContentLanguage), languageName },
                    { typeof(EmailChannelApplication), $"emails-{emailChannelId}" },
                }),
            "Headless" when headlessChannelId > 0 && headlessItemId > 0 =>
                pageLinkGenerator.GetPath<HeadlessContentTab>(new PageParameterValues
                {
                    { typeof(HeadlessEditLayout), headlessItemId },
                    { typeof(HeadlessChannelContentLanguage), languageName },
                    { typeof(HeadlessChannelApplication), $"headless-{headlessChannelId}" },
                }),
            _ when contentItemId > 0 =>
                pageLinkGenerator.GetPath<ContentItemEdit>(new PageParameterValues
                {
                    { typeof(ContentItemEditSection), contentItemId },
                    { typeof(ContentHubFolder), ContentHubSlugs.ALL_CONTENT_ITEMS },
                    { typeof(ContentHubContentLanguage), languageName },
                    { typeof(ContentHubWorkspace), workspaceId },
                }),
            _ => ""
        };

        return path.StartsWith('/') ? path[1..] : path;
    }
}
