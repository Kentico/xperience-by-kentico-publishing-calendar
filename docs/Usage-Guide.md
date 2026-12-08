# Usage Guide

## Installation

Add the admin package to the Xperience by Kentico application project (the one that hosts the administration).

```powershell
dotnet add package Kentico.Xperience.Labs.PublishingCalendar.Admin
```

No code changes are needed. Xperience discovers the package's admin module at startup and registers the application and its client module. Rebuild and restart the application, then sign in to the administration.

## Where it appears

The **Publishing calendar (Labs)** application is in the **Content management** category of the administration (`/admin/publishing-calendar`).

## Permissions

The application uses the standard **View** permission. Administrators see it by default. For other roles, open **Role management**, select the role, and grant **View** for **Publishing calendar (Labs)**.

The calendar shows only what the user's roles can view. Administrators see everything. Other users see:

| Items | Needed permission |
| --- | --- |
| Content hub (reusable) items | **View** in the item's workspace (Content hub) |
| Emails | **View** (Access channel) for the email channel |
| Headless items | **View** (Access channel) for the headless channel |
| Website pages | **Manage permissions** for the website channel (all pages), or **View** (Access channel) plus the **Display** page permission for the page |

Filter options (channels, workspaces, content types, workflow steps) and every count (status totals, day counts, workflow step counts) follow the same rules, so hidden items aren't counted. Workflows are listed only when they apply to a content type the user can see. **Display** is enough to list a page; opening its editor needs **Read**, which the editor checks. Names of the users who last modified items stay visible.

### Waiting on my review

The **Waiting on my review** checkbox keeps a variant when both hold:

- **Workflow role**: the variant is in a workflow step the user can work in, as the editor decides it: one of the user's roles is assigned to the step, or has full control of the workflow. Variants in the final step (scheduled to publish) count when the user can work in the workflow's last custom step. Draft steps never count (everyone can work there; a draft isn't a review). Administrators count only through roles too: in DancingGoat the Administrator role has full control of every workflow.
- **Update permission**: **Update** in the item's workspace (Content hub items); **View** and **Update** for the email or headless channel; for website pages **Manage permissions** for the channel, or **View** (Access channel) plus the **Read** and **Update** page permissions. Administrators have it everywhere.

A role assigned to a step without **Update** sees nothing in this filter, as the [workflow documentation](https://docs.kentico.com/documentation/developers-and-admins/configuration/workflows#create-a-workflow) notes that step roles alone aren't enough. Counts follow the filter. The check uses Xperience's internal workflow role API, so a future Xperience version may change it.

## What the calendar shows

A month, week, or agenda view of content item language variants across all channels (website, email, headless) and the Content hub. Each variant appears on the day of:

| Status | Date used |
| --- | --- |
| Scheduled publish | Scheduled publish date |
| Scheduled unpublish | Scheduled unpublish date |
| Published | Last modified date |
| In workflow | Last modified date (variant is in a custom workflow step) |
| Draft | Last modified date |
| Unpublished | Last modified date |

- Days follow the browser's time zone.
- Each day shows up to 10 published items; use **Load more** for the rest. Other statuses show up to 200 items per day.
- Filter by status, workflow step, content type, language, and channel (including **Content hub (reusable)** for items without a channel). Options within a filter are combined with OR; filters are combined with AND.
- Workspaces are listed under **Content hub (reusable)** in the channel filter when the user can view more than one. They narrow only Content hub items; pages, emails, and headless items follow the channels selected: (selected channels) OR (Content hub items in the selected workspaces). Checking **Content hub (reusable)** selects all of its workspaces; checking some workspaces shows it as partly selected; checking the last unchecked workspace selects the whole Content hub again.
- **Only locked items** (Locking section) shows only variants someone has locked for editing. Shown only when [content locking](https://docs.kentico.com/x/content_locking_xp) is on; when it is off, Xperience treats every item as unlocked.
- **Waiting on my review** (Review section) shows variants waiting on the current user: in a workflow step the user's roles can work in, and that the user can edit. See [Waiting on my review](#waiting-on-my-review). Shown when workflows exist.
- Workflow step counts show the items in each step within the shown month or week, with the other filters applied (not the workflow step filter itself).
- In the month view, a day cell too small to fit its status counts shows one total count (for example, "5 items") instead. Select the day to see its items by status.
- Select a day or item to see details (content type, channel, workspace, language, workflow step, schedule, last modified by) with a link to the item's editor.
