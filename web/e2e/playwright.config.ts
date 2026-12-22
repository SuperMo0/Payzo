import { defineConfig, devices } from "@playwright/test"

export default defineConfig({
  testDir: "tests",
  globalSetup: "./stack.ts",
  forbidOnly: !!process.env.CI,
  reporter: process.env.CI ? [["list"], ["html", { open: "never" }]] : "list",
  use: {
    ...devices["Pixel 7"],
    baseURL: process.env.PAYZO_URL,
    trace: "retain-on-failure",
    // For a machine that has its own Chromium instead of the one Playwright downloads.
    launchOptions: { executablePath: process.env.PLAYWRIGHT_CHROMIUM_PATH },
  },
  projects: [
    { name: "app", testIgnore: "outage.spec.ts" },
    // Stops the servers that every other test needs, so it goes last.
    { name: "outage", testMatch: "outage.spec.ts", dependencies: ["app"] },
  ],
})
