# Slice 3 – "Waiting on my review"

Needs slice 1 (Update permission SQL reuses its predicate builder with permission `Update`). Read `PLAN.md` decisions and `research-my-review.md`; decisions override research (Option B arbiter, full-control counts, final step counts, Draft excluded).

## Server

- `OnlyAwaitingMyReview` bool on `PublishingCalendarFilters` (server-side flag, not client ID list).
- Allowed step IDs: loop non-Draft steps, `IWorkflowStepRoleArbiter.CanWorkWithContentItemInStep(userId, stepId)` (`CMS.ContentWorkflowEngine.Internal`), cached per request; pass as `IN (...)`; none → `1=0`.
- AND Update-permission predicate: same shape as slice 1 view predicate (workspace `Update`, channel app `Update`, page ACL `Update` + `Read`? – verify against decompiled `ContentItemActionWorkspacePermissionEvaluator` / docs and record finding in STATUS open checks). Admin bypass as Kentico does for permissions; arbiter has no admin bypass.
- Counts follow the flag (same CTE).

## Client

- Own `FilterSection` with one checkbox "Waiting on my review"; counted in active filters, reset by Clear; in `requestKey`.

## Tests

- Unit: clause tests.
- Integration test guarding the `.Internal` arbiter dependency; note in `update-xperience` skill.
- e2e: non-admin reviewer (e.g. `DancingGoat.ArticleReviewer` role) with Update permission sees item in Ready for review; without Update does not; Draft items never.

## Docs

- Usage guide: semantics.
