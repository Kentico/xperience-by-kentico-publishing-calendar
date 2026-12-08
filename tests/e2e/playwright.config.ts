import { defineConfig, devices } from "@playwright/test";
import {
  adminStorageStatePath,
  appBaseUrl,
  restrictedStorageStatePath,
  webServerCommand,
  webServerTimeoutMs,
} from "./shared/config";

const isCi = !!process.env.CI;

export default defineConfig({
  testDir: ".",
  testIgnore: ["node_modules/**"],
  // Sign-in can spend 60 seconds waiting for the admin shell, plus form and test steps.
  timeout: 3 * 60_000,
  fullyParallel: true,
  forbidOnly: isCi,
  retries: isCi ? 2 : 0,
  workers: isCi ? 1 : undefined,
  reporter: [["list"], ["html", { open: "never" }]],
  use: {
    baseURL: appBaseUrl,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
  },

  projects: [
    // Refreshes the DancingGoat demo data (content states and dates relative to today) before any spec runs
    {
      name: "demo-data",
      testMatch: /[\\/]shared[\\/]demoData\.setup\.ts/,
    },
    {
      name: "live-site",
      use: { ...devices["Desktop Chrome"] },
      testMatch: /[\\/]live-site[\\/].*\.spec\.ts/,
      dependencies: ["demo-data"],
    },
    {
      name: "admin-setup",
      use: { ...devices["Desktop Chrome"] },
      testMatch: /[\\/]admin[\\/]auth\.setup\.ts/,
      dependencies: ["demo-data"],
    },
    {
      name: "admin-tests",
      use: {
        ...devices["Desktop Chrome"],
        storageState: adminStorageStatePath,
      },
      testMatch: /[\\/]admin[\\/].*\.spec\.ts/,
      dependencies: ["admin-setup"],
    },
    // Non-administrator role + user (created at runtime, not in the CI repository) for permission-scoped views
    {
      name: "restricted-setup",
      use: { ...devices["Desktop Chrome"] },
      testMatch: /[\\/]restricted[\\/]restricted\.setup\.ts/,
      dependencies: ["demo-data"],
    },
    {
      name: "restricted-tests",
      use: {
        ...devices["Desktop Chrome"],
        storageState: restrictedStorageStatePath,
      },
      testMatch: /[\\/]restricted[\\/].*\.spec\.ts/,
      dependencies: ["restricted-setup", "admin-setup"],
    },
  ],

  // Starts DancingGoat unless it is already running (locally). Readiness uses
  // /admin because the live site returns 500 until a license is installed.
  webServer: {
    command: webServerCommand,
    url: `${appBaseUrl}/admin`,
    timeout: webServerTimeoutMs,
    reuseExistingServer: !isCi,
    stdout: "pipe",
  },
});
