import { expect, test } from "@playwright/test";
import { PublishingCalendarPage } from "../admin/publishingCalendarPage";
import { lockItem, restoreLock } from "../shared/contentLock";
import { capture } from "../shared/screenshot";

// README screenshots of the Publishing calendar application, starting signed in. The `demo-data` project
// puts every status within a few days of today and a busy day (two days ago) with paged published items.

// Calendar items per day before paging (PublishingCalendarDataSource.PUBLISHED_ITEMS_PER_DAY)
const publishedItemsPerDay = 10;

test("month view with today's items", async ({ page }) => {
  const calendar = new PublishingCalendarPage(page);

  await calendar.openWithItems();
  await expect(calendar.panelItems().first()).toBeVisible();

  await capture(page, "publishing-calendar-month");
});

test("week view of the busy day", async ({ page }) => {
  const calendar = new PublishingCalendarPage(page);

  await calendar.openWithItems();
  await (
    await calendar.findDayStatusCount("published", publishedItemsPerDay)
  ).click();
  await calendar.switchView("week");
  await expect(calendar.weekItems().first()).toBeVisible();

  await capture(page, "publishing-calendar-week");
});

test("agenda view", async ({ page }) => {
  const calendar = new PublishingCalendarPage(page);

  await calendar.openWithItems();
  await calendar.switchView("agenda");
  await expect(calendar.agendaItems().first()).toBeVisible();

  await capture(page, "publishing-calendar-agenda");
});

test("item details", async ({ page }) => {
  const calendar = new PublishingCalendarPage(page);

  await calendar.openWithItems();
  await calendar.dayStatusCounts().first().click();
  await calendar.panelItems().first().click();
  await expect(calendar.itemDetails()).toBeVisible();

  await capture(page, "publishing-calendar-item-details");
});

// Filter panel with content locking on (the "Only locked items" section shows only then), the "Waiting on my review"
// section, status collapsed, and the channel filter expanded: workspaces under the content hub, one selected
test("filter panel", async ({ page, playwright }) => {
  const api = await playwright.request.newContext();
  const locked = await lockItem(api);
  try {
    const calendar = new PublishingCalendarPage(page);
    await calendar.openWithItems();
    // Status collapsed, so the channel section fits the panel
    await calendar.setFilterSectionExpanded("status", false);
    await calendar.setFilterSectionExpanded("channel", true);
    await calendar.clickOption(calendar.workspaceOptions().first());
    await expect(calendar.lockedFilter()).toBeVisible();
    await expect(calendar.myReviewFilter()).toBeVisible();

    await capture(page, "publishing-calendar-filters", {
      element: calendar.filterPanel(),
    });
  } finally {
    await restoreLock(
      api,
      locked.contentItemId,
      locked.languageName,
      locked.previousSettingEnabled,
    );
    await api.dispose();
  }
});
