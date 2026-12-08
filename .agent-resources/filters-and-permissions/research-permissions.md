# Research 3 – Permission-scoped publishing calendar (XbyK 31.11.0)

Goal: let any marketer open the calendar but only see channels, workspaces and items their roles let them **view**. Read only; no edit/delete checks.

Legend: **[V]** verified (decompiled 31.11.0 assemblies from `D:\.package-cache\nuget\kentico.xperience.*\31.11.0`, or local DancingGoat DB / CI repo), **[D]** Kentico docs, **[I]** inferred.

Decompiled with `ilspycmd` from the 31.11.0 assemblies (sources not kept in the repo).

---

## 1. Permission model

### 1.1 App-level (role → application → permission)
- Table `CMS_ApplicationPermission (RoleID, ApplicationName, PermissionName)` + `CMS_UserRole (UserID, RoleID)`. [V schema via local DB]
- Evaluator: `CMS.Membership.Internal.ApplicationPermissionEvaluator.Evaluate` – role `Administrator` → true; else roles with `(ApplicationName, PermissionName)` ∩ user roles. Cached 1 day, deps `cms.role|all`, `cms.applicationpermission|all`. [V `CMS.Membership.Internal.ApplicationPermissionEvaluator.cs`]
- Admin UI wrapper `UITreeNodeUIPermissionEvaluator`: `user.IsAdministrator()` → success. `UserInfo.IsAdministrator()` is public = `UserAdministrationAccess && IsInRole("Administrator")`. [V]

### 1.2 Channels (dynamic channel applications)
Each channel is its own app; name = `<prefix>_<channel-type GUID>` (lower-case GUID). [V decompiled + DB]

| Channel type | App prefix (public const) | GUID column | "view" permission |
|---|---|---|---|
| Website | `WebPagesApplication.IDENTIFIER` = `Kentico.Xperience.Application.WebPages` (also `CMS.Websites.Internal.WebsiteConstants.WEBSITE_CHANNEL_APPLICATION_PREFIX`) | `CMS_WebsiteChannel.WebsiteChannelGUID` | `View` (UI label "Access channel"); `ManagePermissions` = all page perms |
| Email | `EmailChannelApplication.IDENTIFIER` = `Kentico.Xperience.Application.EmailChannel` | `EmailLibrary_EmailChannel.EmailChannelGUID` | `View` |
| Headless | `HeadlessChannelApplication.IDENTIFIER` = `Kentico.Xperience.Application.HeadlessChannel` | `CMS_HeadlessChannel.HeadlessChannelGUID` | `View` |

Evidence:
- `CMS.Websites.WebsiteChannelApplicationDescriptorProvider.Get` → `new DynamicChannelApplicationDescriptor("Kentico.Xperience.Application.WebPages", WebsiteChannelGUID)`. [V]
- `DynamicApplicationHelper.GetUniqueIdentifier` = `prefix + "_" + descriptor.UniqueIdentifier`; `Headless/EmailChannelDynamicApplicationProvider` pass `*ChannelGUID.ToString()` as UniqueIdentifier. [V]
- Local DB rows: `Kentico.Xperience.Application.EmailChannel_be820547-…|View`, `Kentico.Xperience.Application.WebPages_55e3ae4b-…|View|ManagePermissions`. [V]
- Headless app name format: [I] from same code path; no headless channel in DancingGoat to confirm in DB.
- `UIPermission` attributes: `WebPagesApplication` has `View`, `ManagePermissions`, `OverrideContentLock` + `WebPageAclPermission` Display/Read/Create/Update/Delete/Synchronize; `EmailChannelApplication`/`HeadlessChannelApplication` have View/Create/Update/Delete(/SendEmail)/OverrideContentLock. [V]

### 1.3 Content hub workspaces (reusable items)
- Table `CMS_WorkspaceDataPermission (RoleID, WorkspaceID, ApplicationName, PermissionName)`. Application names in DB: `Kentico.Xperience.Application.ContentHub` and `Kentico.Xperience.Application.Forms`. [V DB]
- `ContentHubApplication.IDENTIFIER` = `Kentico.Xperience.Application.ContentHub`; permissions `View/Create/Update/Delete/Synchronize/OverrideContentLock` via `[WorkspaceDataPermission]`. [V]
- `View` is implicit: every permission set must contain it (`WorkspaceDataPermissionConstants.ImplicitPermissions`, `WorkspacePermissionManager.ValidateWorkspaceDataPermissions`). So "any row for (role, workspace, ContentHub)" ≈ View. [V]
- Evaluator `CMS.Workspaces.WorkspaceDataPermissionEvaluator` (internal; interface `CMS.Workspaces.Internal.IWorkspaceDataPermissionEvaluator` public-in-Internal-ns): admin → true; else role IDs with perm for app+workspace ∩ user roles. Cache deps `cms.role|all`, `cms.workspacedatapermission|all`. [V]
- Admin listing of "workspaces for user": `Kentico.Xperience.Admin.Base.WorkspaceRetriever.GetUserWorkspacesQuery` (internal) = `CMS_Workspace ⋈ CMS_WorkspaceDataPermission ⋈ CMS_UserRole(UserID)` where app+perm; admin → all. Exactly the SQL we'd copy. [V]
- Content hub listing (`ContentHubList`, `[WorkspaceEvaluatePermission("View")]`) is scoped to the workspace in the URL; `ContentHubWorkspaceGuard` checks the item's workspace matches the URL workspace. So a calendar link to a reusable item in a workspace the user can't view → 403 / "object not initialized". [V]

### 1.4 Which items carry what
- Reusable items: `ContentItemWorkspaceID` set, `ContentItemChannelID` NULL. Channel items (pages, emails, headless): workspace NULL, channel set. Local DB: `ws/noch 122`, `nows/ch 78`; CI repo same split. [V] Headless items: [I] same as other channel items.
- So: reusable → workspace View; email/headless → channel app View; web page → channel `View` + page ACL `Read` (or channel `ManagePermissions`, or admin).
- Docs: "Forms and Content hub are scoped under workspaces"; website channel access is role-based, not workspace. [D https://docs.kentico.com/documentation/developers-and-admins/configuration/users/role-management]
- Live-site member roles (`ContentItemMemberRoleRetriever`, `ContentAccessSettings`) are for site visitors, not admin users – ignore. [V]
- No per-language admin permission found in 31.11.0 assemblies. [I – searched type names only]

### 1.5 Page-level ACL (web pages)
Tables (all `CMS.Websites.Internal.*Info`, internal-namespace object types): [V]
- `CMS_WebPageAcl (WebPageAclID, WebPageAclWebPageItemID NULL=channel root, WebPageAclWebsiteChannelID)` – one row per inheritance root (channel root + each page that breaks inheritance).
- `CMS_WebPageAclMapping (WebPageAclMappingWebPageItemID → WebPageAclMappingWebPageAclID)` – **flattened inheritance: every page maps to its effective ACL**. Indexed on both columns. Local DB: 71 pages, 71 mappings, 1 ACL. [V]
- `CMS_WebPageAclRole (WebPageAclRoleWebPageAclID, WebPageAclRoleRoleID)`, `CMS_WebPageAclRolePermission (WebPageAclRolePermissionWebPageAclRoleID, WebPageAclRolePermissionPermissionName)`.
- Permissions: `WebPageAclPermissions` (public, `CMS.Websites`) Display/Read/Create/Update/Delete/Synchronize. `Read` and `Display` are checked individually; others need `Read` too (`WebsiteConstants.IndividuallyCheckedPermissions`). [V] Docs: Read = "view the content of pages"; Display = see in tree. [D https://docs.kentico.com/documentation/developers-and-admins/configuration/users/role-management/page-permission-management]
- Inheritance: propagated from root until a page breaks it [D]; already materialized in `CMS_WebPageAclMapping`, so **no tree-path walk needed** for a per-page check. Tree path only used for subtree checks (`CheckAclSubtreePermission`). [V]
- Admin evaluator `Kentico.Xperience.Admin.Websites.WebPageAclPermissionEvaluator` (internal): channel admin (Administrator or `ManagePermissions` on channel app) → success; else requires channel `View`; then `mapping ⋈ AclRole ⋈ AclRolePermission ⋈ CMS_UserRole(UserID)` names; `Read` passes if present. [V]
- Bulk variant used by listings: `Kentico.Xperience.Admin.Websites.ContentItemAclPermissionsEvaluator` (internal; iface `IContentItemAclPermissionsEvaluator` internal) – admin → all; channels with `ManagePermissions` (`WebsiteChannelAdminProvider.GetManagingWebsiteChannels`, internal) → all; else one query `CMS_WebPageAclMapping WHERE item IN (...) ⋈ ACL perms for UserID, perm = X`. Note it does **not** check channel `View` itself. [V]
- Docs confirm Administrator / Manage permissions bypass all page checks; users without Access channel have no page perms. [D ui-page-permission-checks, page-permission-management]

---

## 2. APIs – public vs internal

| API | Visibility | Bulk? | Use? |
|---|---|---|---|
| `IAuthenticatedUserAccessor.Get()` (`Kentico.Xperience.Admin.Base.Authentication`) → `AdminApplicationUser` (UserInfo) | public | – | yes, current user |
| `UserInfo.IsAdministrator()` | public | – | yes, admin bypass |
| `IWorkspacePermissionEvaluator.Evaluate(perm, typeof(ContentHubApplication), workspaceId)` | public | no (per workspace; cached inside) | yes – loop over all workspaces (few) |
| `IUIPermissionEvaluator.Evaluate(perm)` | public | current app only | only for calendar app itself |
| `IApplicationPermissionEvaluator` (`CMS.Membership.Internal`) | public type, *Internal* ns | no | possible for channels (loop channels) |
| `IDynamicChannelApplicationDescriptorProvider`, `IDynamicChannelPermissionEvaluator` (`CMS.ContentEngine.Internal`) | public type, Internal ns | role-based only | avoid |
| `IDynamicChannelAdminPermissionEvaluator.GetPermittedChannelIds` (exact fit!) | **internal** | yes | can't use |
| `ICurrentUserWorkspaceRetriever` / `IWorkspaceRetriever` | **internal** | yes | can't use; copy SQL |
| `IWebPageAclPermissionEvaluator`, `IContentItemAclPermissionsEvaluator`, `IWebsiteChannelAdminProvider` | **internal** | per page / per list | can't use; copy SQL |
| `IObjectQueryAclPermissionExtender` (`CMS.Websites.Internal`) | public type, Internal ns | joins for ObjectQuery | not useful for our raw SQL |
| `IWebPageAclRolePermissionEvaluator` (`CMS.Websites.Internal`) | public, Internal ns | per page+role | no |
| `WebPageAclPermissions`, `WorkspaceDataPermissions`, `SystemPermissions`, `*Application.IDENTIFIER` consts | public | – | yes, for names |

Conclusion: no public bulk "can user read these items" API. Channels and page ACL must be re-implemented as SQL (copying the internal logic above). Workspaces can use the public `IWorkspacePermissionEvaluator` per workspace, or the same SQL.

---

## 3. Filtering the calendar queries

Current shape (`PublishingCalendarDataSource.cs`): `EVENTS_CTE` (lines 45–78) has a `{1}` slot filled by `BuildFilterClause` (433–472); `Ranked` computes `ROW_NUMBER`/`COUNT` over `Events` (160–176, 213–228). Filtering **inside the Events CTE** keeps counts, caps and paging correct. Post-filtering in memory would break `GroupTotal`, per-day caps (`PUBLISHED_ITEMS_PER_DAY`, `ITEMS_PER_DAY_CAP`) and `OFFSET/FETCH` → **must be SQL**.

Proposed predicate (appended to the Events WHERE when user is not admin; `@UserID` param):

```sql
AND (
  -- reusable: workspace View in Content hub
  (ci.ContentItemChannelID IS NULL AND EXISTS (
     SELECT 1 FROM CMS_WorkspaceDataPermission p
     JOIN CMS_UserRole ur ON ur.RoleID = p.WorkspaceDataPermissionRoleID AND ur.UserID = @UserID
     WHERE p.WorkspaceDataPermissionWorkspaceID = ci.ContentItemWorkspaceID
       AND p.WorkspaceDataPermissionApplicationName = 'Kentico.Xperience.Application.ContentHub'
       AND p.WorkspaceDataPermissionPermissionName = 'View'))
  OR ci.ContentItemChannelID IN ({channel IDs: email/headless with View, website with ManagePermissions})
  OR (ci.ContentItemChannelID IN ({website channel IDs with View only}) AND EXISTS (
     SELECT 1 FROM CMS_WebPageItem wpi
     JOIN CMS_WebPageAclMapping m ON m.WebPageAclMappingWebPageItemID = wpi.WebPageItemID
     JOIN CMS_WebPageAclRole ar ON ar.WebPageAclRoleWebPageAclID = m.WebPageAclMappingWebPageAclID
     JOIN CMS_UserRole ur ON ur.RoleID = ar.WebPageAclRoleRoleID AND ur.UserID = @UserID
     JOIN CMS_WebPageAclRolePermission rp ON rp.WebPageAclRolePermissionWebPageAclRoleID = ar.WebPageAclRoleID
          AND rp.WebPageAclRolePermissionPermissionName = 'Read'
     WHERE wpi.WebPageItemContentItemID = ci.ContentItemID))
)
```

Channel ID sets computed once per request in C# (one small query: `CMS_Channel` ⋈ type tables ⋈ `CMS_ApplicationPermission` ⋈ `CMS_UserRole` on `ApplicationName = prefix + '_' + LOWER(CONVERT(nvarchar(36), guid))`), or fully inline as another EXISTS. Inlined integer lists stay injection-safe (existing pattern, `JoinIds`). If no channel is permitted, emit `1=0` branches rather than `IN ()`.

Perf [I]: EXISTS probes hit indexes `IX_CMS_ContentItem_ContentItemWorkspaceID`, `IX_CMS_WebPageAclMapping_WebPageAclMappingWebPageItemID` (both [V] exist); `CMS_UserRole`/ACL tables are tiny. Event set is already bounded by ≤62 days. Expect negligible overhead; check plan on a large DB. Admins skip the predicate entirely (zero cost).

Also scope the **filter options** (`PublishingCalendarPage.ConfigureTemplateProperties`, `PublishingCalendarPage.cs` lines ~22–33):
- `LoadChannelOptions` (DataSource 268–291): only permitted channels; hide "Content hub (reusable)" if no workspace.
- `LoadWorkflowOptions` (322–370): step `ItemCount` counts all items → leaks; apply same predicate to the count subquery or drop counts for non-admins.
- `LoadContentTypeOptions`/`LoadLanguageOptions`: low risk; leave or scope later.

---

## 4. Page ACL bulk check
- No public bulk API. Internal `ContentItemAclPermissionsEvaluator` shows Kentico's own bulk approach: a single join on `CMS_WebPageAclMapping` (flattened inheritance). [V]
- Reimplementation = the EXISTS above + `ManagePermissions` bypass + channel `View` requirement. No tree path logic needed. ~20 lines SQL. [V logic, I effort]
- Root-level ACL (`WebPageAclWebPageItemID IS NULL`) only matters for page ID 0 (channel root), not for items. [V]

## 5. Calendar app permission
- `PublishingCalendarApplicationPage` already has `[UIPermission(SystemPermissions.VIEW)]` (`PublishingCalendarApplicationPage.cs:18`); app identifier `publishing-calendar-app`. Role management should list it so any role can be granted *View*. [I high confidence – same mechanism as Kentico apps; not tested in UI]
- `PublishingCalendarPage` has `[UIEvaluatePermission(VIEW)]` and commands `Permission = VIEW` (`PublishingCalendarPage.cs:15,36,40`). Admin bypass via `UITreeNodeUIPermissionEvaluator` (`IsAdministrator()` → success). [V]
- Granting app View is then safe once item scoping is in place.

## 6. Design + change list

### Phase 1 – channels + workspaces (+ page ACL, since it's cheap)
1. `PublishingCalendarPage.cs` – inject `IAuthenticatedUserAccessor`; build a `PublishingCalendarAccessScope` (UserID, IsAdmin) per request; pass to data source methods and option loaders. (~+20 lines)
2. New `PublishingCalendarAccessScope.cs` (or inside DataSource) – compute: isAdmin; permitted email/headless channel IDs (View); website channel IDs with View; website channel IDs with ManagePermissions. One SQL query on `CMS_ApplicationPermission ⋈ CMS_UserRole ⋈ channel tables`. Constants from `WebPagesApplication.IDENTIFIER`, `EmailChannelApplication.IDENTIFIER`, `HeadlessChannelApplication.IDENTIFIER`, `ContentHubApplication.IDENTIFIER`, `WebPageAclPermissions.READ`, `SystemPermissions.VIEW`, `WebsiteChannelUIPermissions.MANAGE_PERMISSIONS`. (~80–120 lines)
3. `PublishingCalendarDataSource.cs` – `BuildFilterClause` gets a scope arg and appends the visibility predicate; `@UserID` param in `CreateBaseParameters`; scope `LoadChannelOptions` and `LoadWorkflowOptions`. (~+60–90 lines)
4. Tests: `PublishingCalendarDataSourceTests.cs` – unit tests for clause generation (admin → none; no channels → `1=0`; mixed). (~+60–100 lines)
5. E2E: `tests/e2e` – a non-admin test user/role with limited channel/workspace and a page with broken ACL inheritance; assert hidden items. Needs CI repo data (roles, users? – users aren't in CI by default [I]) → may need seeding in `demoData.setup.ts`. (~100–200 lines; largest unknown)
6. Docs: usage guide note "calendar shows only what your roles allow"; README. (~small)

Rough total: server 200–300 LOC, tests 150–300 LOC. ~1.5–3 dev days incl. e2e role setup.

### Phase 2 (optional)
- Cache scope per user with `IProgressiveCache` and deps `cms.applicationpermission|all`, `cms.userrole|all`, `cms.workspacedatapermission|all`, `cms.role|all`, `cms.webpageaclrolepermission|all` (mirror Kentico). Probably unnecessary.
- Hide/disable "edit" links when user has Display but not Read (not needed if we require Read).

## 7. Risks
- **Drift**: we re-implement internal logic (channel app naming `<prefix>_<guid>`, ACL tables in `CMS.Websites.Internal`, ManagePermissions bypass). Kentico can change tables/semantics in a minor version (page ACL arrived in a 29.x/30.x refresh; tables are "Internal" object types). Mitigate: integration test against DancingGoat DB on every `update-xperience`; keep SQL in one place; use public constants where possible.
- Already depends on raw SQL against system tables, so risk profile is unchanged in kind.
- Administrator check difference: `ApplicationPermissionEvaluator` uses `IsInRole("Administrator")`; admin UI uses `IsAdministrator()` (also requires `UserAdministrationAccess`). Use `IsAdministrator()` (only admin users reach the UI anyway).
- New channel types (e.g. future commerce channels) would be hidden by default (fail-closed) – good.
- Forms workspace permissions irrelevant (forms not in calendar).
- Item-level info leak via filter options and workflow counts if not scoped.
- Headless app-name format inferred, not DB-verified.

## 8. Open questions for user
1. Page ACL: require `Read` (can open the item) or accept `Display` (can see it in tree)? Recommend `Read` (link is useless without it).
2. Workflow step counts in the filter: scope them, or drop counts for non-admins?
3. Should hidden-but-counted items ever be shown as "N hidden"? Recommend no.
4. E2E: OK to create a test role/user in the e2e setup (not CI repo)?
5. Should "ModifiedBy" user names stay visible? (Marketers can't open Users app; low risk.)
