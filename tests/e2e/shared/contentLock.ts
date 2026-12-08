import { type APIRequestContext, expect } from "@playwright/test";
import { appBaseUrl } from "./config";

// DancingGoat's content lock endpoints (examples/DancingGoat/DemoData/DemoDataContentLockService.cs): turn the
// content locking setting on and lock one reusable item, then unlock it and restore the setting.

export interface ContentLockSummary {
  previousSettingEnabled: boolean;
  contentItemId: number;
  languageName: string;
  title: string;
}

/** Turns content locking on and locks one reusable item changed around today. */
export async function lockItem(request: APIRequestContext) {
  const response = await request.post(
    `${appBaseUrl}/api/demo-data/content-lock`,
    {
      headers: { "X-Demo-Data-Refresh": "true" },
    },
  );
  expect(response.status(), await response.text()).toBe(200);
  return (await response.json()) as ContentLockSummary;
}

/** Unlocks the item (when given) and sets the content locking setting. */
export async function restoreLock(
  request: APIRequestContext,
  contentItemId: number,
  languageName: string,
  settingEnabled: boolean,
) {
  const response = await request.post(
    `${appBaseUrl}/api/demo-data/content-lock/restore`,
    {
      headers: { "X-Demo-Data-Refresh": "true" },
      params: { contentItemId, languageName, settingEnabled },
    },
  );
  expect(response.status(), await response.text()).toBe(200);
}
