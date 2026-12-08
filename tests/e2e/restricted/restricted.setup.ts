import fs from "node:fs/promises";
import path from "node:path";
import { expect, test } from "@playwright/test";
import { signInToAdmin } from "../admin/auth";
import {
  appBaseUrl,
  restrictedFixturePath,
  restrictedPassword,
  restrictedStorageStatePath,
} from "../shared/config";
import type { RestrictedFixture } from "./restrictedFixture";

// Runs once (the `restricted-setup` project) after the demo data refresh: creates or resets a non-administrator
// role and user through DancingGoat (POST /api/demo-data/restricted-user, DemoDataRestrictedUserService) – the
// calendar app, the website channel with View only and page permissions on its root (Display + Read; Update off),
// two Content hub workspaces, no email channel, one page whose permissions deny the role, and the "Ready for review"
// workflow step role – then signs in as that user and saves the
// storage state plus what the user should and should not see.
test("create restricted user and persist storage state", async ({ page }) => {
  const response = await page.request.post(
    `${appBaseUrl}/api/demo-data/restricted-user`,
    { headers: { "X-Demo-Data-Refresh": "true" } },
  );
  expect(response.status(), await response.text()).toBe(200);
  const fixture = (await response.json()) as RestrictedFixture;

  await signInToAdmin(page, {
    username: fixture.userName,
    password: restrictedPassword,
  });

  await fs.mkdir(path.dirname(restrictedStorageStatePath), { recursive: true });
  await page.context().storageState({ path: restrictedStorageStatePath });
  await fs.writeFile(restrictedFixturePath, JSON.stringify(fixture, null, 2));
});
