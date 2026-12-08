import { expect, test } from "@playwright/test";
import {
  type CalendarItem,
  itemsOf,
  loadAroundToday,
  sum,
} from "../admin/calendarResults";
import { PublishingCalendarPage } from "../admin/publishingCalendarPage";
import { adminStorageStatePath } from "../shared/config";
import { readRestrictedFixture } from "./restrictedFixture";

// The calendar for a non-administrator (restricted-setup project, restricted/restricted.setup.ts): only the
// channels, workspaces, and pages the user's role can view, in items, filter options, and every count.
// Compares with the administrator, who sees everything. Reads the LoadCalendar command responses
// (POST /admin/api/cmd) for the previous, current, and next month: the demo data puts items around today.

test.describe("publishing calendar permissions", () => {
  test("restricted user sees only permitted channels, workspaces, and pages", async ({
    page,
    browser,
  }) => {
    const fixture = readRestrictedFixture();
    const restricted = await loadAroundToday(page);

    const adminContext = await browser.newContext({
      storageState: adminStorageStatePath,
    });
    const admin = await loadAroundToday(await adminContext.newPage());
    await adminContext.close();

    const restrictedItems = itemsOf(restricted);
    const adminItems = itemsOf(admin);

    // Pages through page permissions on the channel root
    expect(restrictedItems.some((i) => i.channelType === "Website")).toBe(true);
    // No email channel permission
    expect(restrictedItems.filter((i) => i.channelType === "Email")).toEqual(
      [],
    );
    expect(adminItems.some((i) => i.channelType === "Email")).toBe(true);
    // Reusable items only from the permitted workspaces
    const permitted = new Set(fixture.visibleWorkspaceNames);
    expect(
      restrictedItems
        .filter((i) => i.channelType === "")
        .map((i) => i.workspaceName)
        .filter((name) => !permitted.has(name)),
    ).toEqual([]);
    expect(
      adminItems.some(
        (i) => i.channelType === "" && !permitted.has(i.workspaceName),
      ),
    ).toBe(true);
    // The page whose permissions deny the role
    const websiteTitles = (items: CalendarItem[]) =>
      items.filter((i) => i.channelType === "Website").map((i) => i.title);
    expect(websiteTitles(adminItems)).toContain(fixture.deniedPageTitle);
    expect(websiteTitles(restrictedItems)).not.toContain(
      fixture.deniedPageTitle,
    );
  });

  test("counts follow permissions", async ({ page, browser }) => {
    const restricted = await loadAroundToday(page);

    const adminContext = await browser.newContext({
      storageState: adminStorageStatePath,
    });
    const admin = await loadAroundToday(await adminContext.newPage());
    await adminContext.close();

    // Status counts: never more than the administrator's, fewer in total (hidden items are not counted)
    for (const [status, count] of restricted.statusCounts) {
      expect(count, status).toBeLessThanOrEqual(
        admin.statusCounts.get(status) ?? 0,
      );
    }
    expect(sum(restricted.statusCounts)).toBeLessThan(sum(admin.statusCounts));

    // Workflow step counts: per request, scoped the same way
    for (const [stepId, count] of restricted.stepCounts) {
      expect(count, `step ${stepId}`).toBeLessThanOrEqual(
        admin.stepCounts.get(stepId) ?? 0,
      );
    }
    expect(sum(restricted.stepCounts)).toBeLessThan(sum(admin.stepCounts));
  });

  test("filter options list only permitted channels", async ({ page }) => {
    const fixture = readRestrictedFixture();
    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    await calendar.setFilterSectionExpanded("channel", true);

    const ids = await calendar
      .channelFilter()
      .getByTestId("publishing-calendar-channel-filter-option")
      .evaluateAll((options) =>
        options.map((o) => Number(o.getAttribute("data-id"))),
      );

    // Content hub (reusable, id 0: the user can view a workspace) and the website channel
    expect(ids.sort()).toEqual([0, fixture.websiteChannelId].sort());
    for (const hidden of fixture.hiddenChannelIds) {
      expect(ids).not.toContain(hidden);
    }
  });

  test("workspace options list only permitted workspaces", async ({ page }) => {
    const fixture = readRestrictedFixture();
    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    await calendar.setFilterSectionExpanded("channel", true);

    // Listed under the content hub option, by display name
    const ids = await calendar
      .workspaceOptions()
      .evaluateAll((options) =>
        options.map((o) => Number(o.getAttribute("data-id"))),
      );
    expect(ids).toEqual(fixture.visibleWorkspaceIds);
  });

  test("workflow step options show scoped counts", async ({ page }) => {
    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    await calendar.setFilterSectionExpanded("workflow-step", true);

    const shown = await calendar
      .workflowStepFilter()
      .getByTestId("publishing-calendar-workflow-step-filter-option-count")
      .allTextContents();
    const legend = await calendar
      .statusFilters()
      .getByTestId("publishing-calendar-status-filter-count")
      .allTextContents();

    // Every entry in a step is also an entry of some status in the same range
    const stepTotal = shown.reduce((total, c) => total + Number(c), 0);
    const legendTotal = legend.reduce((total, c) => total + Number(c), 0);
    expect(stepTotal).toBeLessThanOrEqual(legendTotal);
  });
});
