# Slice 1 – role-based visibility

Scope: feature 3 of `PLAN.md`. Read `PLAN.md` decisions first; they override `research-permissions.md` where they differ (page ACL `Display`, not `Read`; counts scoped, not dropped).

## Server

- Current user per request: inject `IAuthenticatedUserAccessor` in `PublishingCalendarPage`; `IsAdministrator()` → no predicate (zero cost).
- One access-scope object (e.g. `PublishingCalendarAccessScope`) computed per request: user ID, isAdmin, permitted workspace IDs (Content hub `View`), email/headless channel IDs with `View`, website channel IDs with `ManagePermissions` (all pages), website channel IDs with `View` only (page ACL check). App names `<prefix>_<lower guid>`; use public `*Application.IDENTIFIER` / permission constants where they exist.
- Visibility predicate appended in the `Events` CTE via `BuildFilterClause` (research §3 SQL, but ACL permission `Display`). Empty sets → `1=0`, never `IN ()`. Inlined int lists only; user ID as `@UserID` parameter.
- Filter options follow permissions: `LoadChannelOptions` (only permitted channels; "Content hub (reusable)" only if ≥1 workspace), content type / language options limited to what the user can see is optional – decide by cost, note in STATUS.
- Workflow step counts: today global, loaded once in `ConfigureTemplateProperties` (`LoadWorkflowOptions`). Change to per-request counts from the same `Events` CTE + filter + permission clause (date range, other filters), returned with `LoadCalendar`; client shows them. Step list (names) can stay in template properties; only counts move.
- Keep all filtering in SQL; no in-memory filtering.

## Tests

- Unit: clause generation (admin → none; no permissions → `1=0`; mixed sets) in `PublishingCalendarDataSourceTests.cs`.
- Integration test (or test category) guarding copied internal logic (channel app name format, ACL tables) – runnable during `update-xperience`; add a line to `.claude/skills/update-xperience` telling it to run it.
- e2e: non-admin role + user created in test setup (not CI repo) with limited channel/workspace, and a page with an ACL denying `Display`; assert hidden items, filter options, counts. Admin path still passes.

## Docs

- `README.md` / `docs/Usage-Guide.md`: calendar shows only what the user's roles allow; how to grant app access in Role management.
