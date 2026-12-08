import { type APIRequestContext, expect, test } from "@playwright/test";
import {
  filterAroundToday,
  itemsOf,
  loadAroundToday,
  sum,
} from "../admin/calendarResults";
import { PublishingCalendarPage } from "../admin/publishingCalendarPage";
import { appBaseUrl } from "../shared/config";
import { readRestrictedFixture } from "./restrictedFixture";

// "Waiting on my review" for a non-administrator: the restricted role works in the "Ready for review" step
// (restricted-setup, DemoDataRestrictedUserService) and reads pages through the channel root page permissions.
// The filter needs the step role AND content Update permission: page Update on the root is off by default and
// turned on through POST /api/demo-data/restricted-user/page-update. Serial: the second test turns it on;
// afterAll turns it off again.

async function setPageUpdate(api: APIRequestContext, enabled: boolean) {
  const response = await api.post(
    `${appBaseUrl}/api/demo-data/restricted-user/page-update`,
    {
      headers: { "X-Demo-Data-Refresh": "true" },
      params: { enabled },
    },
  );
  expect(response.status(), await response.text()).toBe(200);
}

test.describe.serial("publishing calendar waiting on my review", () => {
  let api: APIRequestContext;

  test.beforeAll(async ({ playwright }) => {
    api = await playwright.request.newContext();
    await setPageUpdate(api, false);
  });

  test.afterAll(async () => {
    await setPageUpdate(api, false);
    await api.dispose();
  });

  test("without page Update nothing waits on my review", async ({ page }) => {
    const fixture = readRestrictedFixture();
    const all = await loadAroundToday(page);
    // The user sees items in the review step (it can read the pages), so the empty result comes from Update
    expect(
      itemsOf(all).some((i) => i.workflowStepName === fixture.reviewStepName),
    ).toBe(true);

    // loadAroundToday ends on the next month: reopen on the current one
    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    const range = await filterAroundToday(calendar, page, () =>
      calendar.clickOption(calendar.myReviewFilter()),
    );

    expect(itemsOf(range)).toEqual([]);
    expect(sum(range.statusCounts)).toBe(0);
    expect(sum(range.stepCounts)).toBe(0);
  });

  test("with page Update, items in my step wait on my review, drafts never", async ({
    page,
  }) => {
    const fixture = readRestrictedFixture();
    await setPageUpdate(api, true);

    const all = itemsOf(await loadAroundToday(page));
    const calendar = new PublishingCalendarPage(page);
    await calendar.open();
    await expect(calendar.filterSection("my-review")).toHaveAttribute(
      "data-expanded",
      "true",
    );
    const range = await filterAroundToday(calendar, page, () =>
      calendar.clickOption(calendar.myReviewFilter()),
    );
    await expect(calendar.filterSection("my-review")).toHaveAttribute(
      "data-applied-count",
      "1",
    );
    await expect(calendar.filterPanel()).toHaveAttribute(
      "data-active-count",
      "1",
    );

    const items = itemsOf(range);
    expect(items.length).toBeGreaterThan(0);
    // Only the role's step (no full control, final step maps to "Ready for publishing"); never drafts
    expect(
      items.filter((i) => i.workflowStepName !== fixture.reviewStepName),
    ).toEqual([]);
    expect(items.filter((i) => i.status === "draft")).toEqual([]);
    expect(items.map((i) => i.title)).not.toContain(fixture.deniedPageTitle);
    // Every visible item in the step qualifies: they are all pages that inherit the root's Update
    expect(items.map((i) => i.id).sort()).toEqual(
      all
        .filter((i) => i.workflowStepName === fixture.reviewStepName)
        .map((i) => i.id)
        .sort(),
    );
    // Counts follow the filter
    expect(sum(range.statusCounts)).toBe(items.length);
    expect([...range.stepCounts.keys()]).toEqual([fixture.reviewStepId]);

    // Clear filters unchecks it
    await calendar.clearFiltersButton().click();
    await calendar.waitForLoad();
    await expect(calendar.filterSection("my-review")).toHaveAttribute(
      "data-applied-count",
      "0",
    );
  });
});
