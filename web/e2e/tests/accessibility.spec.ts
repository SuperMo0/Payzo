import { test } from "@playwright/test"
import { expectAccessible, expectFits, LOOKS } from "../accessibility.ts"

// A small, cheap phone.
test.use({
  viewport: { width: 360, height: 640 },
  contextOptions: { reducedMotion: "reduce" },
})

const PATHS = ["/", "/pay", "/scan", "/activity", "/me"]

for (const { language, theme } of LOOKS) {
  test(`every tab is accessible: ${language}, ${theme}`, async ({ page }) => {
    await page.addInitScript((settings) => {
      localStorage.setItem("payzo.preferences", settings)
    }, JSON.stringify({ language, theme }))
    for (const path of PATHS) {
      await test.step(path, async () => {
        await page.goto(path)
        await page.getByRole("heading", { level: 1 }).waitFor()
        await expectAccessible(page)
        await expectFits(page)
      })
    }
  })
}
