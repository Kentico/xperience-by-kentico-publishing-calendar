# Filters and permissions – status

Research done, decisions in `PLAN.md`. Nothing built.

## Components

| Component | Verdict | Effort | State |
| --- | --- | --- | --- |
| Role-based visibility (channels, workspaces, email/headless, page ACL `Display`) incl. filter options + all counts | doable | 2–3.5 days | not started; build first |
| Workflow step counts per request (filters + permissions) | small | in above | not started |
| Workspace filter, grouped under "Content hub" in channel filter | easy | ~0.5 day | not started |
| "Waiting on my review" (step role AND Update permission) | moderate | ~1.5–2 days, after visibility | not started |
| "Only locked items" checkbox | easy | ~0.5 day | not started |

## Open checks

- Update-permission SQL for my review: inferred to mirror the view checks (workspace, channel app, page ACL); not verified.
- Headless channel app name format: inferred from code; DancingGoat has no headless channel.
- Copied internal permission logic can drift on Xperience updates: add integration test, run in `update-xperience`.

## Pending decisions

None.
