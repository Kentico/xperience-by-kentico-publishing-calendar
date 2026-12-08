# Filters and permissions – plan

Three features for the publishing calendar:

1. Workspace multi-select filter
2. "Waiting on my review": items in a workflow step the current user can move forward
3. Role-based visibility: channels, workspaces, content items, web page ACL (stretch)

Goal of 3: any marketer can be granted the calendar app without seeing content they can't access. Only view checks; the calendar only links to items.

Research (2026-12-07, Xperience 31.11.0): `research-workspace-filter.md`, `research-my-review.md`, `research-permissions.md`.

## Decisions (user, 2026-12-07)

- **Workspace + channel logic**: `(selected channels) OR (content hub AND workspace IN selected)`. Workspaces narrow only content hub items; pages, emails, headless stay governed by the channel filter. Design idea: show workspaces as a group under "Content hub" in the channel filter (reuse `GroupedMultiSelectFilter`), so the OR logic is visible and no separate section can conflict.
- **App permission**: non-admin roles can be granted the calendar app in Role management (UI app permissions appear there automatically). Confirmed by user.
- **Counts follow filters + permissions**: every count (status totals, day counts, workflow step counts) reflects active filters and the user's permissions.
- **Filter options follow permissions**: a user with only the default workspace and no channels sees only that workspace's items, only those filter options, and counts for that subset.
- **My review needs both** workflow step role AND content Update permission (docs: role assignment alone is not enough, https://docs.kentico.com/documentation/developers-and-admins/configuration/workflows#create-a-workflow).
- **Full-control workflow roles count**, still with content Update permission.
- **Final step (scheduled publish) counts**, still with content Update permission. Moving back to draft needs only Update; moving forward from "Ready for review" needs that step's role.
- **Page ACL**: `Display` is enough (not `Read`).
- **"Modified by" names**: stay visible.
- **e2e**: OK to create a non-admin test role and user.
- **My review step-role check**: `IWorkflowStepRoleArbiter` (`.Internal`), `CanWorkWithContentItemInStep(userId, stepId)` once per step (cached; not N+1), allowed step IDs passed into SQL as `IN (...)`. Exact Kentico rule; integration test in `update-xperience` guards the `.Internal` dependency.
- **My review UI**: own filter section with one checkbox "Waiting on my review" (`FilterSection`), counted in active filters, reset by Clear.
- **My review excludes Draft** (arbiter returns true for everyone in Draft; draft is not a review). (2026-12-08)
- **Channel permission semantics** (2026-12-08): email/headless channel `View` = access channel + view its items; `Update` = change them (new drafts). Website: `View` (Access channel) = access; page `Display` = in tree, `Read` = view content, `Update` = new drafts / publish without workflow. So my review needs view access AND `Update`.
- **CI repository + DB are test dependencies** (2026-12-08): changing them without test changes can break tests; expected, not a risk to track.
- **"Only locked items" checkbox** (2026-12-08), same section style; checked hides non-locked items. See design notes.

## Design notes

- All filtering stays in SQL in the `Events` CTE (`BuildFilterClause`); in-memory filtering breaks counts, day caps, paging.
- Workflow step counts (`LoadWorkflowOptions`, `PublishingCalendarDataSource.cs:325-345`) are today global and loaded once: every variant in the step, ignoring date range, other filters, permissions. Must change to per-request counts using the same filter + permission clause.
- Content locking (https://docs.kentico.com/x/content_locking_xp), verified by decompiling 31.11.0 `CMS.ContentEngine` / `Kentico.Xperience.Admin.Base`:
  - Lock is per language variant: `CMS_ContentItemLanguageMetadata.ContentItemLanguageMetadataLockedByUserID` (+ `...LockedWhen`). Filter: `lm.ContentItemLanguageMetadataLockedByUserID IS NOT NULL` in `BuildFilterClause`.
  - On/off setting: key `CMSEnableContentLocking`, read via public `ISettingsService` (Kentico's `IContentLockingSettings` is `.Internal`). Admin treats every item as unlocked when off (`ContentLockStateEvaluator`), so hide the checkbox and ignore the flag when off.
  - e2e: settings keys are not in the CI repository; test setup must turn the setting on and lock an item.
- My review = (step-role check) AND (Update permission check). Update check reuses the permission SQL from feature 3 with a different permission name, so build 3 first.

## Open


## Slice log

- 2026-12-07: research done; decisions recorded.
- 2026-12-08: slice 1 (role-based visibility) built: per-request access scope, SQL visibility predicate in `Events` CTE, scoped channel/content type/workflow options, per-request workflow step counts; unit + DB integration (`DancingGoatDatabase`) + e2e restricted user tests.
- 2026-12-08: slice 2 built: workspace filter under the content hub channel option (channel OR group, scoped options, hub/workspace checkbox interaction in STATUS) and "Only locked items" (setting-gated via `ISettingsService`); unit + e2e tests, DancingGoat content lock endpoint, filter panel screenshot.
- 2026-12-08: slice 3 built: "Waiting on my review" (`OnlyAwaitingMyReview`, arbiter steps per request without Draft, content Update scope from the refactored permission-parameterized access scope; page Update needs Read per Kentico), Review filter section; unit + DB integration (arbiter via in-process Xperience init) + e2e (restricted role step role, page Update toggle endpoint, admin), screenshots regenerated.
- 2026-12-08: security review follow-up: day keys must be `yyyy-MM-dd` (keys echo in every row); workflow options for non-admins limited to workflows scoped to a visible content type (user picked this over per-item check: no extra item scan). Tunnel reachability of sample demo-data endpoints not a concern (admin password public).
