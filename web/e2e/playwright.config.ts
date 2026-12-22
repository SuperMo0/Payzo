import { existsSync } from "node:fs"
import { defineConfig, devices, webkit } from "@playwright/test"

/**
 * The engine of Safari. It keeps the cookies of a sign-in only over HTTPS, also on localhost. GitHub
 * always runs this; a computer does if Playwright's WebKit is installed there.
 */
const safari = {
  name: "safari",
  testMatch: "journeys.spec.ts",
  use: {
    ...devices["iPhone 15"],
    baseURL: process.env.PAYZO_HTTPS_URL,
    ignoreHTTPSErrors: true, // its certificate is made up on the spot
    launchOptions: {},
  },
}
const hasSafari = !!process.env.CI || existsSync(webkit.executablePath())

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
    ...(hasSafari ? [safari] : []),
    // Stops the servers that every other test needs, so it goes last.
    {
      name: "outage",
      testMatch: "outage.spec.ts",
      dependencies: ["app", ...(hasSafari ? ["safari"] : [])],
    },
  ],
})
