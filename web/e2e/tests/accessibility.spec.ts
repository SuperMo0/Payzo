import { expect, type Page } from "@playwright/test"
import {
  expectAccessible,
  expectFits,
  LOOKS,
  SCREENS,
} from "../accessibility.ts"
import { test, throughSignIn } from "../customer.ts"

// A small, cheap phone.
test.use({
  viewport: { width: 360, height: 640 },
  contextOptions: { reducedMotion: "reduce" },
})

const choose = (page: Page, look: (typeof LOOKS)[number]) =>
  page.addInitScript((settings) => {
    localStorage.setItem("payzo.preferences", settings)
  }, JSON.stringify(look))

for (const look of LOOKS) {
  const name = `${look.language}, ${look.theme}`

  test(`every screen is accessible and fits: ${name}`, async ({ page }) => {
    await choose(page, look)
    for (const path of SCREENS) {
      await test.step(path, async () => {
        await page.goto(path)
        await page.getByRole("heading", { level: 1 }).waitFor()
        await expectAccessible(page)
        await expectFits(page)
      })
    }
    await test.step("an error", async () => {
      await page.route("**/api/v1/welcome", (route) => route.abort())
      await page.goto("/")
      await page.getByRole("alert").waitFor()
      await expect(page.getByRole("heading", { level: 1 })).toHaveCount(1)
      await expectAccessible(page)
      await expectFits(page)
    })
  })

  test(`every step of the sign-in is accessible and fits: ${name}`, async ({
    page,
  }) => {
    await choose(page, look)
    await page.context().clearCookies()
    await throughSignIn(page, async (screen) => {
      await test.step(screen, async () => {
        await expectAccessible(page)
        await expectFits(page)
      })
    })
  })
}
