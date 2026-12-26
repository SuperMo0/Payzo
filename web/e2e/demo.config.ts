import { defineConfig, devices } from "@playwright/test"

/**
 * Visits a demo that is running (deploy/demo), as somebody does who has only its address:
 *
 *   DEMO_URL=https://payzo.example pnpm --filter @payzo/e2e test:demo
 */
export default defineConfig({
  testDir: "demo",
  forbidOnly: !!process.env.CI,
  timeout: 120_000,
  expect: { timeout: 15_000 },
  reporter: "list",
  use: {
    ...devices["Pixel 7"],
    baseURL: process.env.DEMO_URL,
    ignoreHTTPSErrors: !!process.env.DEMO_HAS_LOCAL_CERTIFICATES,
    trace: "retain-on-failure",
    launchOptions: { executablePath: process.env.PLAYWRIGHT_CHROMIUM_PATH },
  },
})
