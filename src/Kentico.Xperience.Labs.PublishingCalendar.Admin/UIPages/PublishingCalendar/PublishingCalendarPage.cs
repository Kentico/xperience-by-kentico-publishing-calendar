using CMS.Core;
using CMS.Helpers;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Labs.PublishingCalendar.Admin;

[assembly: UIPage(
    uiPageType: typeof(PublishingCalendarPage),
    parentType: typeof(PublishingCalendarApplicationPage),
    slug: "calendar",
    name: "Calendar",
    templateName: "@kentico/xperience-labs-publishing-calendar-admin/PublishingCalendar",
    order: 0,
    Icon = Icons.Calendar)]

namespace Kentico.Xperience.Labs.PublishingCalendar.Admin;

[UIEvaluatePermission(SystemPermissions.VIEW)]
internal class PublishingCalendarPage(
    IPageLinkGenerator pageLinkGenerator,
    IAuthenticatedUserAccessor authenticatedUserAccessor,
    ISettingsService settingsService)
    : Page<PublishingCalendarPageClientProperties>
{
    private readonly PublishingCalendarDataSource dataSource = new(pageLinkGenerator);

    public const string LOAD_CALENDAR_COMMAND = "LoadCalendar";
    public const string LOAD_DAY_ITEMS_COMMAND = "LoadDayItems";

    /// <summary>
    /// Settings key that turns content locking on (Kentico's <c>ContentLockingSettingsConstants.ENABLE_CONTENT_LOCKING_SETTING_KEY</c>, internal).
    /// </summary>
    internal const string CONTENT_LOCKING_SETTING_KEY = "CMSEnableContentLocking";

    /// <summary>
    /// Items load on the client because day boundaries depend on the browser's time zone.
    /// Filter options follow the user's access scope.
    /// </summary>
    public override async Task<PublishingCalendarPageClientProperties> ConfigureTemplateProperties(PublishingCalendarPageClientProperties properties)
    {
        var scope = await GetAccessScope(CancellationToken.None);

        properties.LoadCalendarCommandName = LOAD_CALENDAR_COMMAND;
        properties.LoadDayItemsCommandName = LOAD_DAY_ITEMS_COMMAND;
        properties.DayItemsPageSize = PublishingCalendarDataSource.DAY_ITEMS_PAGE_SIZE;
        properties.ContentTypes = await PublishingCalendarDataSource.LoadContentTypeOptions(scope, CancellationToken.None);
        properties.Channels = await PublishingCalendarDataSource.LoadChannelOptions(scope, CancellationToken.None);
        properties.Workspaces = await PublishingCalendarDataSource.LoadWorkspaceOptions(scope, CancellationToken.None);
        properties.Languages = await PublishingCalendarDataSource.LoadLanguageOptions(CancellationToken.None);
        properties.Workflows = await PublishingCalendarDataSource.LoadWorkflowOptions(scope, CancellationToken.None);
        properties.ContentLockingEnabled = IsContentLockingEnabled();

        return properties;
    }

    [PageCommand(CommandName = LOAD_CALENDAR_COMMAND, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> LoadCalendar(LoadCalendarParams commandParams, CancellationToken cancellationToken) =>
        ResponseFrom(await dataSource.LoadCalendar(
            commandParams with { Filters = PublishingCalendarDataSource.ApplyContentLocking(commandParams.Filters, IsContentLockingEnabled()) },
            await GetAccessScope(cancellationToken), cancellationToken));

    [PageCommand(CommandName = LOAD_DAY_ITEMS_COMMAND, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> LoadDayItems(LoadDayItemsParams commandParams, CancellationToken cancellationToken) =>
        ResponseFrom(await dataSource.LoadDayItems(
            commandParams with { Filters = PublishingCalendarDataSource.ApplyContentLocking(commandParams.Filters, IsContentLockingEnabled()) },
            await GetAccessScope(cancellationToken), cancellationToken));

    /// <summary>Read per request: Xperience treats every item as unlocked while the setting is off.</summary>
    private bool IsContentLockingEnabled() =>
        ValidationHelper.GetBoolean(settingsService[CONTENT_LOCKING_SETTING_KEY], false);

    /// <summary>Per request: administrators skip every permission check (no SQL predicate).</summary>
    private async Task<PublishingCalendarAccessScope> GetAccessScope(CancellationToken cancellationToken)
    {
        var user = await authenticatedUserAccessor.Get();

        return user.IsAdministrator()
            ? PublishingCalendarAccessScope.Administrator
            : await PublishingCalendarAccessScope.Load(user.UserID, cancellationToken);
    }
}
