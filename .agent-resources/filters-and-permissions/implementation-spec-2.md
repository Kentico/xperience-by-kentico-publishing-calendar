# Slice 2 – workspace filter + "Only locked items"

Needs slice 1 (filter options follow permissions). Read `PLAN.md` decisions + design notes and `research-workspace-filter.md`.

## Workspace filter

- Logic: `(selected channels) OR (content hub AND workspace IN selected)`. Workspaces narrow only content hub items.
- UI: workspaces as a group under "Content hub" inside the channel filter (reuse `GroupedMultiSelectFilter` if present, else follow the grouped pattern already used for workflow steps). Selecting the "Content hub" group = all permitted workspaces.
- Options: only workspaces the user can view (slice 1 scope). Hide group children when only one workspace.
- Server: `WorkspaceIds` on `PublishingCalendarFilters` (trailing default), `AreFiltersValid` cap, clause in `BuildFilterClause`.

## Only locked items

- Checkbox section (`FilterSection` style), counted in active filters, reset by Clear. Checked → `lm.ContentItemLanguageMetadataLockedByUserID IS NOT NULL`.
- Read `CMSEnableContentLocking` via `ISettingsService`; off → hide checkbox, ignore flag server-side. Pass enabled flag in template properties.

## Tests

- Unit: clause tests for both.
- e2e: workspace narrowing; locked filter (setup turns the setting on and locks an item; restore after). Update page object section keys.
- Screenshots: update `tests/e2e/screenshots` if filter panel capture changes; run and look.

## Docs

- Filter list in `README.md` / `docs/Usage-Guide.md`.
