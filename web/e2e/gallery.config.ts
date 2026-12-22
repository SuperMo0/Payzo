import { defineConfig, devices } from "@playwright/test"

/** Opens the gallery's stories on their own. They need no server, so this runs without Docker. */
export default defineConfig({
  testDir: "gallery",
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  reporter: process.env.CI ? [["list"], ["html", { open: "never" }]] : "list",
  webServer: {
    command: "pnpm run build && pnpm run preview",
    cwd: "../gallery",
    env: { FORCE_COLOR: "0" },
    // On a free port, so several checkouts can run their tests at once.
    wait: { stdout: /http:\/\/127\.0\.0\.1:(?<gallery_port>\d+)/ },
  },
  use: {
    ...devices["Pixel 7"],
    viewport: { width: 360, height: 640 }, // a small, cheap phone
    contextOptions: { reducedMotion: "reduce" },
    baseURL: `http://127.0.0.1:${process.env.GALLERY_PORT}`,
    trace: "retain-on-failure",
    // For a machine that has its own Chromium instead of the one Playwright downloads.
    launchOptions: { executablePath: process.env.PLAYWRIGHT_CHROMIUM_PATH },
  },
})
