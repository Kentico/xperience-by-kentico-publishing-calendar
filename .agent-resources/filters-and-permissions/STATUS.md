# Filters and permissions – status

Slice 1 (role-based visibility) and slice 2 (workspace filter, "Only locked items") built 2026-12-08. Decisions in `PLAN.md`.

## Components

| Component | Verdict | Effort | State |
| --- | --- | --- | --- |
| Role-based visibility (channels, workspaces, email/headless, page ACL `Display`) incl. filter options + all counts | doable | 2–3.5 days | done (slice 1): `PublishingCalendarAccessScope` per request, `BuildVisibilityClause` in `Events` CTE; unit, DB integration, e2e tests |
| Workflow step counts per request (filters + permissions) | small | in above | done (slice 1): per day counts from the `Events` CTE with LoadCalendar; client sums over shown range |
| Workspace filter, grouped under "Content hub" in channel filter | easy | ~0.5 day | done (slice 2): `WorkspaceIds` in the channel OR group, `ChannelFilter.tsx`; unit + e2e tests |
| "Waiting on my review" (step role AND Update permission) | moderate | ~1.5–2 days, after visibility | not started |
| "Only locked items" checkbox | easy | ~0.5 day | done (slice 2): `LockedOnly` → `LockedByUserID IS NOT NULL`, setting via `ISettingsService`; unit + e2e tests |

## Slice 1 notes

- Filter options scoped: channels (permitted channels; "Content hub (reusable)" only with ≥1 workspace), content types (EXISTS over visible items, cheap: visibility predicate uses only `ci`), workflow steps (final steps listed only when a visible variant is in them). Languages not scoped (list of all languages, no item info).
- Workflow step counts: calendar entries per day and step, all filters except the workflow step filter itself (same as status totals ignoring the status toggles), summed by the client over the shown month/week. Same entry semantics as status totals (a variant with an activity and a scheduled-unpublish entry in range counts twice). Before: variants in the step, global.
- Website `ManagePermissions` → all pages without `View` (mirrors Kentico's evaluator order). Unknown channel kinds hidden (fail closed).
- e2e: DancingGoat `POST /api/demo-data/restricted-user` (DemoData, overlay recorded) creates role `PublishingCalendar.E2ERestricted` + user `calendar-restricted` at runtime (CI serialization off), root page ACL Display+Read, one not-published leaf page breaks inheritance and denies the role (recorded in role description, restored next run).
- DancingGoat roles all have website `ManagePermissions`, so their page ACL path is never used; only the e2e role exercises it.

## Slice 2 notes

- Workspace filter: `PublishingCalendarFilters.WorkspaceIds` (trailing default) joins the channel filter's OR group: `(ci.ContentItemChannelID IN (...)) OR (ci.ContentItemChannelID IS NULL AND ci.ContentItemWorkspaceID IN (...))`. Content hub (ID 0) selected → workspaces ignored. Capped in `AreFiltersValid`; ints inlined. The visibility clause still applies, so posting a non-permitted workspace ID shows nothing extra.
- Options: `LoadWorkspaceOptions` = workspaces with Content hub `View` (admin: all, also empty ones), by display name. Client lists them under "Content hub (reusable)" only when that option is listed and there are ≥2 workspaces.
- Interaction (chosen, not a user decision): checking "Content hub" = channel 0, clears explicit workspaces, every workspace shows checked. Checking a workspace = that workspace only, hub indeterminate. Unchecking a workspace while the hub is checked = the other workspaces. Checking the last unchecked workspace collapses to the hub; unchecking the last checked one clears it. Section Clear and the panel Clear reset both. Applied count = channel IDs + workspace IDs (hub = 1).
- "Only locked items": own section "Locking" (expanded by default, one checkbox), counted in active filters, reset by Clear, in `requestKey`. `ContentLockingEnabled` template property from `CMSEnableContentLocking` (`ISettingsService`, read per request); off → section hidden and the page drops `LockedOnly` (`ApplyContentLocking`) before querying.
- Counts: status totals, day counts, and workflow step counts all come from the same `Events` CTE, so both filters apply to them (step counts drop only the workflow step filter). Unit test `BuildWorkflowStepCountsQuery_Follows_Workspace_And_Locked_Filters`.
- e2e: `admin/publishing-calendar-filters.spec.ts` (workspace narrowing: workspace-only items are reusable from that workspace; channel + workspace total = channel total + workspace total; hub/workspace checkbox interaction; locked filter shows only the locked item; section hidden when the setting is off). DancingGoat `POST /api/demo-data/content-lock` (+ `/restore`) enables the setting and locks one reusable non-published item as the administrator via `IContentItemManager.TryLock`; the spec restores the previous setting value in `afterAll`. Restricted e2e role now has two workspaces (Events, Ltd.); fixture `visibleWorkspaceIds`/`visibleWorkspaceNames`; spec checks the workspace options equal them. LoadCalendar response helpers moved to `admin/calendarResults.ts`.
- Screenshot: new `images/screenshots/publishing-calendar-filters.png` (filter panel, locking on, channel section with workspaces), in README.
## Open checks

- Update-permission SQL for my review: inferred to mirror the view checks (workspace, channel app, page ACL); not verified.
- Headless channel app name format: inferred from code; DancingGoat has no headless channel (integration test checks website + email only).
- Copied internal permission logic can drift on Xperience updates: `dotnet test --filter TestCategory=DancingGoatDatabase` (explicit tests, `AccessScopeDatabaseTests`), step added to `update-xperience` skill.
- Query plan on a large database with the ACL EXISTS not checked (DancingGoat: 71 pages).
- README screenshots: only the new filter panel capture added; the other four not regenerated (UI they show unchanged; locking section hidden while the setting is off). No capture of the restricted view.
- Locking while a demo data refresh runs: not checked. The e2e lock is undone in fterAll; if a run aborts, POST /api/demo-data/content-lock/restore (or unlocking in the admin) cleans up.

## Pending decisions

None.
