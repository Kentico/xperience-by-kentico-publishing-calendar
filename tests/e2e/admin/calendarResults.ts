import type { Page, Response } from "@playwright/test";
import { PublishingCalendarPage } from "./publishingCalendarPage";

// LoadCalendar command responses (POST /admin/api/cmd): items, per day status counts, and per day workflow
// step counts the calendar received while an action ran. Lets specs check server results (items, scoping)
// without relying on captions.

export interface CalendarItem {
  id: string;
  title: string;
  status: string;
  channelType: string;
  workspaceName: string;
  workflowStepName: string;
}

export interface CalendarRange {
  items: Map<string, CalendarItem>;
  statusCounts: Map<string, number>;
  stepCounts: Map<number, number>;
}

interface LoadCalendarResult {
  counts: { day: string; status: string; count: number }[];
  items: CalendarItem[];
  workflowStepCounts: { day: string; stepId: number; count: number }[];
}

/** Merges the LoadCalendar results received while `action` runs. Month grids overlap at their edge weeks: keyed by day. */
export async function collectCalendarResults(
  page: Page,
  action: () => Promise<void>,
): Promise<CalendarRange> {
  const results: Promise<LoadCalendarResult>[] = [];
  const listener = (response: Response) => {
    const body = response.request().postData() ?? "";
    if (
      response.url().endsWith("/admin/api/cmd") &&
      /\bLoadCalendar\b/.test(body)
    ) {
      results.push(
        response
          .json()
          .then((json: { result: LoadCalendarResult }) => json.result),
      );
    }
  };
  page.on("response", listener);
  try {
    await action();
  } finally {
    page.off("response", listener);
  }

  const range: CalendarRange = {
    items: new Map(),
    statusCounts: new Map(),
    stepCounts: new Map(),
  };
  const dayStatus = new Map<string, number>();
  const dayStep = new Map<string, { stepId: number; count: number }>();
  for (const result of await Promise.all(results)) {
    result.items.forEach((item) => range.items.set(item.id, item));
    result.counts.forEach((c) =>
      dayStatus.set(`${c.day}|${c.status}`, c.count),
    );
    result.workflowStepCounts.forEach((c) =>
      dayStep.set(`${c.day}|${c.stepId}`, { stepId: c.stepId, count: c.count }),
    );
  }
  dayStatus.forEach((count, key) => {
    const status = key.split("|")[1];
    range.statusCounts.set(
      status,
      (range.statusCounts.get(status) ?? 0) + count,
    );
  });
  dayStep.forEach(({ stepId, count }) =>
    range.stepCounts.set(stepId, (range.stepCounts.get(stepId) ?? 0) + count),
  );
  return range;
}

/** Opens the calendar and merges the LoadCalendar results of the previous, current, and next month. */
export async function loadAroundToday(page: Page): Promise<CalendarRange> {
  const calendar = new PublishingCalendarPage(page);
  return collectCalendarResults(page, async () => {
    await calendar.open();
    await calendar.navigate(-1);
    await calendar.navigate(2);
  });
}

/**
 * On the open calendar (current month): runs `applyFilters` (which must change the filters, so the current month
 * reloads), then merges the LoadCalendar results of the current, previous, and next month. Ends on the current month.
 */
export async function filterAroundToday(
  calendar: PublishingCalendarPage,
  page: Page,
  applyFilters: () => Promise<void>,
): Promise<CalendarRange> {
  const range = await collectCalendarResults(page, async () => {
    await applyFilters();
    await calendar.waitForLoad();
    await calendar.navigate(-1);
    await calendar.navigate(2);
  });
  await calendar.navigate(-1);
  return range;
}

export function itemsOf(range: CalendarRange): CalendarItem[] {
  return [...range.items.values()];
}

export function sum(counts: Map<unknown, number>): number {
  return [...counts.values()].reduce((total, c) => total + c, 0);
}
