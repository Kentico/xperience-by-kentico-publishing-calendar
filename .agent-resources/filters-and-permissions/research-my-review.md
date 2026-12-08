# Research: "Waiting on my review" filter / badge

Verdict: **moderate-easy**. ~1–1.5 days incl. tests. Bulk check is cheap (role→step set computed once per request, reuse existing step-ID filter).

Legend: [V] verified in code/decompiled IL/docs, [I] inferred.

## 1. How the calendar gets workflow info today [V]

- Raw SQL via `ConnectionHelper`-style query in `src/Kentico.Xperience.Labs.PublishingCalendar.Admin/UIPages/PublishingCalendar/PublishingCalendarDataSource.cs`.
- `EVENTS_CTE` (lines ~45-77): `LEFT JOIN CMS_ContentWorkflowStep wfs ON wfs.ContentWorkflowStepID = lm.ContentItemLanguageMetadataContentWorkflowStepID`; status `in-workflow` when `wfs.ContentWorkflowStepType = @CustomWorkflowStep` (3).
- `DETAIL_JOINS` (lines ~108-140): joins `CMS_ContentWorkflowStep ws` + `CMS_ContentWorkflow w` for step/workflow names+icon. Step ID itself is NOT returned in `DETAIL_COLUMNS` (lines 80-106).
- `LoadWorkflowOptions` (lines 322-370): workflows/steps + per-step item counts.
- `BuildFilterClause` (lines ~430-470): `WorkflowStepIds` → `AND lm.ContentItemLanguageMetadataContentWorkflowStepID IN (...)`. Empty array = no filter.
- No per-user permission filtering anywhere: calendar shows all items to anyone with app VIEW (`PublishingCalendarPage.cs` `[UIEvaluatePermission(SystemPermissions.VIEW)]`).

## 2. XbyK workflow role model

### Tables / Info classes [V]
| Concept | Info class (public, `CMS.ContentWorkflowEngine`) | Table | Key columns |
|---|---|---|---|
| Step roles ("Roles that can work with this step") | `ContentWorkflowStepRoleInfo` (`cms.contentworkflowsteprole`) | `CMS_ContentWorkflowStepRole` | `ContentWorkflowStepRoleContentWorkflowStepID`, `ContentWorkflowStepRoleRoleID` |
| Workflow full-control roles | `ContentWorkflowRoleInfo` (`cms.contentworkflowrole`) | `CMS_ContentWorkflowRole` | `ContentWorkflowRoleContentWorkflowID`, `ContentWorkflowRoleRoleID` |
| Scope (content types) | `ContentWorkflowContentTypeInfo` | `CMS_ContentWorkflowContentType` | workflow ID, content type ID |
| Step type | `ContentWorkflowStepType` enum: None=0, SystemDraft=1, Custom=3, SystemFinal=4 | | |

Table names verified from `examples/DancingGoat/App_Data/CIRepository/@global/cms.class/cms.contentworkflowsteprole.xml` / `cms.contentworkflowrole.xml` (`ClassTableName`).

Scope is by content type only (one workflow per type), not by channel. Docs: https://docs.kentico.com/documentation/developers-and-admins/configuration/workflows.html

### The decision logic the admin uses [V, decompiled CMS.ContentWorkflowEngine 31.11.0]
`CMS.ContentWorkflowEngine.WorkflowStepRoleArbiter` (internal class) implements `CMS.ContentWorkflowEngine.Internal.IWorkflowStepRoleArbiter` (public interface, but `.Internal` namespace = unsupported, may change without notice):

- `CanWorkWithContentItemInStep(userId, stepId)`
- `CanWorkWithContentItemInCurrentStep(userId, contentItemId, languageName)` (no step → true)
- `HasFullControl(userId, workflowId)`

Logic (`CanWorkWithContentItemInStepInternal`):
1. SystemDraft step → true (everyone).
2. User in any full-control role of the workflow → true.
3. SystemFinal step → evaluate the workflow's **last custom step** instead (if none → true).
4. Else: user in any role assigned to the step (`user.IsInRole(roleName)`).

Roles come from `CMS.ContentWorkflowEngine.Internal.ContentWorkflowRolesRetriever` (public sealed, `.Internal`): `GetWorkflowStepRoles(stepId)`, `GetFullControlRoles(workflowId)`, both progressive-cached (10 min, deps `cms.contentworkflowsteprole|all`, `cms.contentworkflowrole|all`, `cms.role|all`).

**No Administrator bypass** in the arbiter: `UserInfo.IsInRole` is plain role-dict lookup; `IsAdministrator()` is only `IsInRole("Administrator") && UserAdministrationAccess` and is not called by the arbiter. Admins pass only because DancingGoat (and default setups, [I]) bind the `Administrator` role as full control (`CIRepository/@global/cms.contentworkflowrole/*.xml` — all 3 DancingGoat workflows).

"Approve/move forward/publish": same check for all — step roles may edit, move next/previous; on last custom step also publish. Full-control roles may do everything incl. direct publish (docs above).

### Admin UI usage [V, decompiled Kentico.Xperience.Admin.Base 31.11.0]
- `Kentico.Xperience.Admin.Base.ContentItemWorkflowStateProvider` (internal): `CanCurrentUserWorkWithItem = arbiter.CanWorkWithContentItemInStep(user.UserID, stepId)`; also builds `RequiredRoles` from step+full-control roles.
- `ContentItemActionsBuilder`: `canWorkWithContentItemInCurrentStep` from arbiter, AND separately each action has `Permission = "Update"` evaluated by `IContentItemActionWorkspacePermissionEvaluator` (workspace/channel/page permissions).
- Docs confirm 3 layers: workflow roles + app permission + (pages) Read/Update page permissions. https://docs.kentico.com/guides/digital-marketing/work-with-content-governance/content-workflow-best-practices.html
- Also used in Admin.Websites (`WebPageActionsBuilder`, `WebPageChangeWorkflowStepBase`, ...) and Headless/DigitalMarketing (emails: `IEmailConfigurationWorkflowStepRoleArbiter.CanWorkWithContentItemInScheduledStep`).

Public vs internal summary:
- Public & supported: `ContentWorkflowStepInfo`, `ContentWorkflowInfo`, `ContentWorkflowStepRoleInfo`, `ContentWorkflowRoleInfo`, `ContentWorkflowStepType`, `RoleInfo`, `UserRoleInfo`, `UserInfo.IsInRole`, `IInfoProvider<T>`, `IAuthenticatedUserAccessor`.
- Public type but `.Internal` namespace (works via DI, unsupported): `IWorkflowStepRoleArbiter`, `IContentWorkflowRolesRetriever`.
- Internal: `WorkflowStepRoleArbiter`, `ContentItemWorkflowStateProvider`, the workspace permission evaluator logic.

## 3. Current admin user + roles in a UIPage [V]
- `Kentico.Xperience.Admin.Base.Authentication.IAuthenticatedUserAccessor` (public): `Task<AdminApplicationUser> Get()`. Inject into page ctor (Kentico's own pages do: `RoleUserList`, `NonAdministratorRoleWhereConditionProvider`).
- `Kentico.Membership.AdminApplicationUser : UserInfo` → `UserID`, `IsInRole(name)`, `IsAdministrator()`.
- Role IDs: `CMS_UserRole` (`CMS.Membership.UserRoleInfo`: `UserID`, `RoleID`) [V, decompiled CMS.Membership 31.11.0; no expiry column].

## 4. Bulk vs per item [V logic, I perf]
Arbiter only depends on step (+ workflow), not on item. So compute once per request the set of **custom step IDs the user can work in**, then filter items by step ID. Number of steps is small (tens), so either works:

Option A (public API / SQL, recommended): one query
```sql
SELECT s.ContentWorkflowStepID
FROM CMS_ContentWorkflowStep s
WHERE s.ContentWorkflowStepType = 3 -- Custom
  AND (EXISTS (SELECT 1 FROM CMS_ContentWorkflowStepRole sr
               INNER JOIN CMS_UserRole ur ON ur.RoleID = sr.ContentWorkflowStepRoleRoleID AND ur.UserID = @UserID
               WHERE sr.ContentWorkflowStepRoleContentWorkflowStepID = s.ContentWorkflowStepID)
    OR EXISTS (SELECT 1 FROM CMS_ContentWorkflowRole wr
               INNER JOIN CMS_UserRole ur ON ur.RoleID = wr.ContentWorkflowRoleRoleID AND ur.UserID = @UserID
               WHERE wr.ContentWorkflowRoleContentWorkflowID = s.ContentWorkflowStepWorkflowID))
```
Or inline as a correlated `EXISTS` in `BuildFilterClause` against `lm.ContentItemLanguageMetadataContentWorkflowStepID` (no ID list, no MAX_FILTER_IDS issue). Cost: trivial; tables tiny.

Option B (exact Kentico semantics): loop custom steps, call `IWorkflowStepRoleArbiter.CanWorkWithContentItemInStep(userId, stepId)` (cached per step). Matches admin exactly but uses `.Internal` API. Same result as A for Custom steps (A replicates rules 2 and 4).

Per-item `CanWorkWithContentItemInCurrentStep` is unnecessary and would be N queries (+ cache) — avoid.

Scope: only `Custom` steps = "waiting on review". Exclude Draft (everyone can) and SystemFinal (scheduled/published; arbiter maps it to last custom step — could include "scheduled publish I could cancel", but not "review"). [I: SystemFinal rows in metadata rarely matter; current `LoadWorkflowOptions` shows them only when count>0.]

## 5. Gaps / pitfalls
1. **Permission layer not covered**: role check ≠ "can actually act". Admin also requires Update permission (workspace for reusable/headless, page ACL Read+Update for pages, app access per channel). Calendar today ignores permissions entirely, so the filter would be "steps my roles cover", possibly showing items in workspaces/pages the user can't update. Replicating workspace/page-ACL checks in bulk = hard (internal evaluators, page ACL inheritance). Recommend: label "Waiting on my roles"/tooltip "Items in workflow steps your roles can approve", accept gap; [I] most sites align step roles with content permissions.
2. **Admins**: DancingGoat gives Administrator full control on all workflows → admin sees every in-workflow item; filter looks like a no-op for admin. Not a bug (matches Kentico); worth a tooltip. Do not add special `IsAdministrator()` bypass — Kentico doesn't.
3. **Empty step set**: current filter semantics "empty array = no filter". If computed client-side as an ID list and the user has no steps, sending `[]` would show everything. Use a server-side boolean (`OnlyMyReview`) that emits `AND 1 = 0` / EXISTS clause, not an ID list from the client.
4. **Interaction with step filter**: AND with existing `WorkflowStepIds` (both clauses), so works naturally server-side.
5. **Status interaction**: filter implicitly limits to `in-workflow` items; scheduled-publish/unpublish entries of in-workflow items? Scheduled items are in final step [I] → excluded. Fine.
6. **Request key / caching**: `PublishingCalendarTemplate.tsx:147` builds `requestKey` from filters — add the flag or it won't refetch.
7. **Role changes mid-session**: compute per request (cheap), not in `ConfigureTemplateProperties`, so it's current.
8. **Testing**: e2e needs a non-admin user with a reviewer role. Role `DancingGoat.ArticleReviewer` exists in CIRepository (`@global/cms.role/dancinggoat.articlereviewer.xml`) bound to `DancingGoat.ReadyForReview` step; users are not in CI repo [I] → e2e must create one or test admin-only path. Unit-test the SQL clause like existing `BuildFilterClause_*` tests (`tests/Kentico.Xperience.Labs.PublishingCalendar.Tests/PublishingCalendarDataSourceTests.cs`).
9. `.Internal` API churn if Option B used; Option A depends on table/column names (stable, CI-repo-visible) but duplicates logic.

## UX recommendation
Both, cheaply:
- **Filter toggle** "Waiting on me" (checkbox/switch in `FilterPanel.tsx` above workflow-step multiselect, counts in active-filter badge). Primary value.
- **Badge** on in-workflow events the user can act on (small "Your review" pill or accent in `StatusBadge.tsx`/`SidePanel.tsx`; month/week chips maybe just an icon). Needs per-event `CanCurrentUserReview` bool: compute in SQL via same EXISTS in `DETAIL_COLUMNS` (CASE WHEN ... THEN 1), or return step ID + send `myStepIds` set to client.
- Optional: in side panel show required roles (like admin's `RequiredRoles`), nice-to-have.

## Concrete change list (rough)
Server (~80-120 LOC):
- `PublishingCalendarModels.cs`: `PublishingCalendarFilters` + `bool OnlyAwaitingMyReview = false`; `PublishingCalendarEvent` + `bool CanCurrentUserReview`.
- `PublishingCalendarPage.cs`: inject `IAuthenticatedUserAccessor`; get `UserID` in each command; pass to data source.
- `PublishingCalendarDataSource.cs`: `@UserID` param in `CreateBaseParameters`; EXISTS clause in `BuildFilterClause` when flag set; `CASE ... AS CanCurrentUserReview` in `DETAIL_COLUMNS`; map in reader (~line 500). Counts query uses same CTE so counts auto-filter.
Client (~60-100 LOC):
- `calendarModel.ts`: filter field + default, event field.
- `FilterPanel.tsx`: toggle.
- `PublishingCalendarTemplate.tsx`: requestKey, active filter count, payload mapping.
- `StatusBadge.tsx` / `SidePanel.tsx` / chips: badge; CSS in `publishing-calendar.css`.
Tests: unit tests for clause (~3), e2e toggle smoke; screenshots update per AGENTS.md (`tests/e2e/screenshots`).
Docs: usage guide note on semantics (roles only, not permissions).

Effort: ~1 day dev + 0.5 day tests/screenshots. Permission-accurate version (workspace + page ACL): +2-4 days, hard, internal APIs.

## Open questions for user
1. Semantics: roles-only ("steps my roles cover") OK, or must it respect workspace/page/channel Update permissions too (much harder)?
2. Should full-control roles count? (Kentico says yes; makes filter a no-op for admins in DancingGoat.)
3. Include items in SystemFinal (scheduled publish awaiting) as "mine" if user could cancel/publish? Recommendation: no, Custom steps only.
4. Option A (own SQL over public tables) vs Option B (`.Internal` `IWorkflowStepRoleArbiter`, exact parity, unsupported API)?
5. UX: toggle only, badge only, or both? Label wording ("Waiting on me" vs "Waiting on my roles")?
6. E2E: OK to create a non-admin test user with `DancingGoat.ArticleReviewer` role in setup?
