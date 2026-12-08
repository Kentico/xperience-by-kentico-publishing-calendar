import { expect, type APIRequestContext, test } from "@playwright/test";
import {
  type ContentLockSummary,
  lockItem,
  restoreLock,
} from "../shared/contentLock";
import {
  type CalendarRange,
  filterAroundToday,
  itemsOf,
  sum,
} from "./calendarResults";
import { PublishingCalendarPage } from "./publishingCalendarPage";

// Workspace filter (workspaces under the content hub channel option), "Only locked items", and "Waiting on my review".
// Reads the LoadCalendar command responses for the previous, current, and next month (calendarResults.ts):
// the `demo-data` setup project puts items around today.

const contentHubChannelId = 0;

function total(range: CalendarRange): number {
  return sum(range.statusCounts);
}

test.describe("publishing calendar workspace filter", () => {
  test("workspaces narrow only content hub items", async ({ page }) => {
    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    await calendar.setFilterSectionExpanded("channel", true);

    // DancingGoat has four workspaces; the administrator sees all of them
    await expect(calendar.workspaceOptions()).toHaveCount(4);

    // Workspace with the most reusable items around today
    const counts: { option: number; name: string; count: number }[] = [];
    const workspaceCount = await calendar.workspaceOptions().count();
    for (let i = 0; i < workspaceCount; i++) {
      const option = calendar.workspaceOptions().nth(i);
      const range = await filterAroundToday(calendar, page, () =>
        calendar.clickOption(option),
      );
      const items = itemsOf(range);
      // Only reusable items of that workspace
      expect(items.filter((item) => item.channelType !== "")).toEqual([]);
      expect(new Set(items.map((item) => item.workspaceName)).size).toBe(
        items.length > 0 ? 1 : 0,
      );
      counts.push({
        option: i,
        name: items[0]?.workspaceName ?? "",
        count: total(range),
      });
      await calendar.clickOption(option);
    }
    const busiest = counts.reduce((a, b) => (b.count > a.count ? b : a));
    expect(busiest.count).toBeGreaterThan(0);
    const workspace = calendar.workspaceOptions().nth(busiest.option);

    // A real channel: one of the options other than the content hub
    const channel = calendar
      .channelFilter()
      .getByTestId("publishing-calendar-channel-filter-option")
      .nth(1);
    await expect(channel).not.toHaveAttribute(
      "data-id",
      String(contentHubChannelId),
    );

    const channelOnly = await filterAroundToday(calendar, page, () =>
      calendar.clickOption(channel),
    );
    const channelAndWorkspace = await filterAroundToday(calendar, page, () =>
      calendar.clickOption(workspace),
    );
    await expect(calendar.channelOption(contentHubChannelId)).toHaveAttribute(
      "data-checked",
      "mixed",
    );
    await expect(calendar.filterPanel()).toHaveAttribute(
      "data-active-count",
      "2",
    );

    // (channel) OR (content hub AND workspace): the channel's items are unaffected, the workspace's items are added
    expect(total(channelAndWorkspace)).toBe(total(channelOnly) + busiest.count);
    expect(
      itemsOf(channelAndWorkspace).filter(
        (item) =>
          item.channelType === "" && item.workspaceName !== busiest.name,
      ),
    ).toEqual([]);
  });

  test("content hub option selects all of its workspaces", async ({ page }) => {
    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    await calendar.setFilterSectionExpanded("channel", true);
    const hub = calendar.channelOption(contentHubChannelId);
    const workspaces = calendar.workspaceOptions();
    const workspaceCount = await workspaces.count();

    await calendar.clickOption(hub);
    await expect(hub).toHaveAttribute("data-checked", "true");
    for (let i = 0; i < workspaceCount; i++) {
      await expect(workspaces.nth(i)).toHaveAttribute("data-checked", "true");
    }
    await expect(calendar.channelFilter()).toHaveAttribute(
      "data-selected-count",
      "1",
    );

    // Unchecking one workspace keeps the others
    await calendar.clickOption(workspaces.first());
    await expect(hub).toHaveAttribute("data-checked", "mixed");
    await expect(workspaces.first()).toHaveAttribute("data-checked", "false");
    await expect(calendar.channelFilter()).toHaveAttribute(
      "data-selected-count",
      String(workspaceCount - 1),
    );

    // Checking it again selects the whole content hub
    await calendar.clickOption(workspaces.first());
    await expect(hub).toHaveAttribute("data-checked", "true");
    await expect(calendar.channelFilter()).toHaveAttribute(
      "data-selected-count",
      "1",
    );

    // Section Clear resets channels and workspaces
    await calendar.filterSectionClear("channel").click();
    await calendar.waitForLoad();
    await expect(hub).toHaveAttribute("data-checked", "false");
    await expect(calendar.filterPanel()).toHaveAttribute(
      "data-active-count",
      "0",
    );
  });
});

// Turns the content locking setting on and locks one reusable item; afterwards unlocks it and restores the
// setting's previous value. Serial: the second test turns the setting off.
test.describe.serial("publishing calendar locked filter", () => {
  let api: APIRequestContext;
  let locked: ContentLockSummary = {
    previousSettingEnabled: false,
    contentItemId: 0,
    languageName: "",
    title: "",
  };

  test.beforeAll(async ({ playwright }) => {
    api = await playwright.request.newContext();
    locked = await lockItem(api);
  });

  test.afterAll(async () => {
    await restoreLock(
      api,
      locked.contentItemId,
      locked.languageName,
      locked.previousSettingEnabled,
    );
    await api.dispose();
  });

  test("only locked items shows the locked item", async ({ page }) => {
    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    await expect(calendar.filterSection("locked")).toHaveAttribute(
      "data-expanded",
      "true",
    );

    const range = await filterAroundToday(calendar, page, () =>
      calendar.clickOption(calendar.lockedFilter()),
    );
    await expect(calendar.filterSection("locked")).toHaveAttribute(
      "data-applied-count",
      "1",
    );
    await expect(calendar.filterPanel()).toHaveAttribute(
      "data-active-count",
      "1",
    );
    const titles = itemsOf(range).map((item) => item.title);
    expect(titles).toContain(locked.title);
    expect(titles.filter((title) => title !== locked.title)).toEqual([]);
    expect(total(range)).toBeGreaterThan(0);

    // Clear filters unchecks it
    await calendar.clearFiltersButton().click();
    await calendar.waitForLoad();
    await expect(calendar.filterSection("locked")).toHaveAttribute(
      "data-applied-count",
      "0",
    );
  });

  test("locked section is hidden while content locking is off", async ({
    page,
  }) => {
    await restoreLock(api, locked.contentItemId, locked.languageName, false);

    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    await expect(calendar.filterSection("status")).toBeVisible();
    await expect(calendar.filterSection("locked")).toHaveCount(0);
  });
});

// "Waiting on my review" for the administrator: DancingGoat binds Administrator as full control on every workflow,
// so every non-draft step counts, and administrators hold every content permission.
test.describe("publishing calendar my review filter", () => {
  test("administrator sees workflow items, never drafts", async ({ page }) => {
    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    await expect(calendar.filterSection("my-review")).toHaveAttribute(
      "data-expanded",
      "true",
    );

    const range = await filterAroundToday(calendar, page, () =>
      calendar.clickOption(calendar.myReviewFilter()),
    );
    await expect(calendar.filterPanel()).toHaveAttribute(
      "data-active-count",
      "1",
    );

    const items = itemsOf(range);
    expect(items.length).toBeGreaterThan(0);
    expect(items.filter((i) => i.workflowStepName === "")).toEqual([]);
    expect(items.filter((i) => i.status === "draft")).toEqual([]);
    expect(items.some((i) => i.status === "in-workflow")).toBe(true);
    expect(total(range)).toBe(items.length);

    // Section Clear unchecks it
    await calendar.filterSectionClear("my-review").click();
    await calendar.waitForLoad();
    await expect(calendar.filterSection("my-review")).toHaveAttribute(
      "data-applied-count",
      "0",
    );
  });
});
