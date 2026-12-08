# Research 1: multi-select workspace filter — feasibility

Verdict: **easy**. ~0.5 day incl. tests. Paths below relative to `src/Kentico.Xperience.Labs.PublishingCalendar.Admin/` unless noted.

## 1. How existing filters work (verified)

- **Options**: loaded server-side once, in `PublishingCalendarPage.ConfigureTemplateProperties` (`UIPages/PublishingCalendar/PublishingCalendarPage.cs:28-38`) via static `PublishingCalendarDataSource.Load*Options` (raw SQL through `ConnectionHelper.ExecuteReaderAsync`; e.g. `LoadChannelOptions` `PublishingCalendarDataSource.cs:268-291`, which prepends a pseudo option ID 0 "Content hub (reusable)"). Passed as client props (`PublishingCalendarModels.cs:5-14`).
- **Filtering is server-side**. Client sends `filters` (ID arrays) with `LoadCalendar` / `LoadDayItems` page commands (`PublishingCalendarTemplate.tsx:147-212`; `requestKey` string at :147 lists each filter's IDs to trigger reloads). Server record `PublishingCalendarFilters(int[]? ContentTypeIds, int[]? ChannelIds, int[]? WorkflowStepIds, int[]? LanguageIds = null)` (`PublishingCalendarModels.cs:27`). `BuildFilterClause` (`PublishingCalendarDataSource.cs:433-472`) inlines distinct int IDs as `AND ... IN (...)` into the `Events` CTE `{1}` slot (:45-78), where `ci` (CMS_ContentItem) is already joined. OR within, AND across. `AreFiltersValid` (:399-402) caps each list at `MAX_FILTER_IDS`.
- **Client UI**: `FilterPanel.tsx:191-220` renders one `<MultiSelectFilter>` per filter with `{...sectionToggle("<key>")}`, `options`, `selectedIds`, `OnChange` → `onChangeFilters({...filters, xIds})`, `testId`. Options mapped to `FilterOption {id,name,icon,count?}` in `PublishingCalendarTemplate.tsx:255-283`. `FilterSectionKey` union at `MultiSelectFilter.tsx:26-27` (duplicated in e2e `tests/e2e/admin/publishingCalendarPage.ts:13`). `CalendarFilters`/`emptyFilters` in `calendarModel.ts:92-104`. Active count sums lengths at `PublishingCalendarTemplate.tsx:312-317`.

## 2. Which items carry a workspace

- Detail query **already** joins `CMS_Workspace wsp ON wsp.WorkspaceID = ci.ContentItemWorkspaceID` and selects `ci.ContentItemWorkspaceID`, `wsp.WorkspaceDisplayName` (`PublishingCalendarDataSource.cs:97-98, 122-123`); `WorkspaceName` already on events (`PublishingCalendarModels.cs:97`), shown in `SidePanel.tsx:242-245` and `AgendaView.tsx:142-145` only when non-empty. Workspace ID is used for the content hub edit URL (:487, :575).
- **Verified from the committed CI repo** (`examples/DancingGoat/App_Data/CIRepository`): all 122 `@global/cms.contentitem/*.xml` (reusable, `ContentItemIsReusable=True`) have `<ContentItemWorkspaceID>`; **0** files in `DancingGoatPages/cms.contentitem` and `DancingGoatEmails/cms.contentitem` (web pages, emails; `ContentItemIsReusable=False`, `ContentItemChannelID` set) have it. So web page and email items have NULL workspace.
- Headless items: none in DancingGoat; **inferred** same as other channel-bound items (NULL workspace).
- Docs: "Content in the Content hub always belongs to one specific workspace" (https://docs.kentico.com/guides/digital-marketing/work-with-reusable-content/organize-assets-in-content-hub.html). Workspace-scoped apps listed: Content hub, Forms only (https://docs.kentico.com/documentation/developers-and-admins/configuration/users/role-management/workspaces). Website channel access is role-based, not workspace.
- Workspaces in DancingGoat: Default (`KenticoDefault`), Dancing Goat Commerce, Events, Ltd. (`@global/cms.workspace/*.xml`).

Net: workspace filter effectively = "reusable items in workspace X". It overlaps the channel filter's "Content hub (reusable)" pseudo option (channel ID 0 == `ContentItemChannelID IS NULL` == has workspace).

## 3. Change list

Server (~40 lines):
- `PublishingCalendarModels.cs`: add `int[]? WorkspaceIds = null` to `PublishingCalendarFilters` (trailing default keeps existing positional test calls compiling); `record PublishingCalendarWorkspaceOption(int Id, string Name)`; `Workspaces` prop on client properties.
- `PublishingCalendarDataSource.cs`: `LoadWorkspaceOptions` (`SELECT WorkspaceID, WorkspaceDisplayName FROM CMS_Workspace ORDER BY WorkspaceDisplayName`, optionally only workspaces with content items, like content types :249); `BuildFilterClause` add `AND ci.ContentItemWorkspaceID IN (...)`; add to `AreFiltersValid` array; update doc comments (:43, Models :22-26).
- `PublishingCalendarPage.cs`: set `properties.Workspaces`.
- Tests `tests/Kentico.Xperience.Labs.PublishingCalendar.Tests/PublishingCalendarDataSourceTests.cs`: clause test + validity test (~15 lines).

Client (~35 lines):
- `calendarModel.ts`: `WorkspaceOption`, `workspaceIds` in `CalendarFilters` + `emptyFilters`.
- `MultiSelectFilter.tsx`: add `"workspace"` to `FilterSectionKey`.
- `PublishingCalendarTemplate.tsx`: prop type, `workspaceOptions` memo (icon e.g. `xp-folder`, matching SidePanel), `requestKey`, `activeFilterCount`, pass to FilterPanel.
- `FilterPanel.tsx`: prop + one `<MultiSelectFilter section="workspace" label="Workspace" hint="Only reusable content items belong to a workspace." testId="publishing-calendar-workspace-filter">`; update header comment.
- Optional: hide section when only one workspace exists (as workflow steps hide when empty, FilterPanel.tsx:176).

E2E/docs (~30 lines): `tests/e2e/admin/publishingCalendarPage.ts` (section key union, `workspaceFilter()` locator), one spec "workspace filter narrows counts" in `publishing-calendar.spec.ts`; README/`docs/Usage-Guide.md` filter list; maybe screenshot refresh (`npm run screenshots`).

## Pitfalls

- **Channel items have no workspace**: selecting any workspace hides all pages/emails/headless items. Decide semantics: (a) plain `IN` (simple; hint text explains), or (b) only constrain reusable items: `AND (ci.ContentItemWorkspaceID IN (...) OR ci.ContentItemWorkspaceID IS NULL)` — less surprising combined with channel filter, but then the filter never narrows channel items. Recommend (a) + hint; it AND-combines naturally with channel filter (picking a website channel + a workspace yields empty, which is correct).
- **Overlap with "Content hub (reusable)" channel pseudo option**: alternative design = make workspaces sub-options of that channel option (grouped filter). More UI work; not needed.
- **Default workspace**: just a normal row (`KenticoDefault`, display name "Default"); may be renamed/deleted (docs above). Don't special-case by code name. In single-workspace projects the filter is useless → consider hiding when `workspaces.length <= 1`.
- **Version availability**: min supported Xperience is 31.11.0 (`Directory.Packages.props:9-13`), and the existing query already depends on `CMS_Workspace` / `ContentItemWorkspaceID`, so no new version risk. (When workspaces were introduced — inferred ~v30 — irrelevant here.)
- **Permissions**: calendar already ignores workspace permissions (README.md:25, docs/Usage-Guide.md:21). The option list would expose names of all workspaces to any role with View on the app; consistent with current stance but worth a line in docs. Filtering options/items by the user's workspace permissions would be a bigger, separate change.
- Performance: `ContentItemWorkspaceID` predicate on already-joined `ci`; negligible. Inferred that the column is indexed (FK); not checked.
- No `WorkspaceInfo` API needed since code uses raw SQL; assembly reflection not performed (not needed).
