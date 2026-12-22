import { expect, test as visitor } from "@playwright/test"
import { test } from "../customer.ts"

test("Home shows the logo in the language of the app", async ({ page }) => {
  await page.goto("/")
  await expect(page.getByRole("img", { name: "بايزو" })).toBeVisible()

  await page.getByRole("link", { name: "ملفي" }).tap()
  await page.getByLabel("English").check()
  await page.getByRole("link", { name: "Home" }).tap()

  await expect(page.getByRole("img", { name: "Payzo" })).toBeVisible()
})

visitor("the sign-in shows it too", async ({ page }) => {
  await page.goto("/")
  await expect(page.getByRole("img", { name: "بايزو" })).toBeVisible()

  await page.getByRole("button", { name: "English" }).tap()

  await expect(page.getByRole("img", { name: "Payzo" })).toBeVisible()
})

test("the logo in 3D comes after the words, and moves nothing when it does", async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 })
  let deliver = () => {}
  const delayed = new Promise<void>((resolve) => (deliver = resolve))
  await page.route(/\.(avif|webp)$/, async (route) => {
    await delayed
    await route.continue()
  })
  const title = page.getByRole("heading", { level: 1 })
  await page.goto("/")
  await expect(title).toBeVisible()
  const flat = page.locator("svg[viewBox='0 0 100 100']")
  await expect(flat).toBeVisible()
  const before = await title.boundingBox()

  deliver()

  await expect(flat).toBeHidden()
  expect(await title.boundingBox()).toEqual(before)
})

test("a phone on which the picture doesn't arrive keeps the flat logo", async ({
  page,
}) => {
  await page.route(/\.(avif|webp)$/, (route) => route.abort())
  await page.goto("/")
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible()
  await page.waitForLoadState("networkidle")

  await expect(page.locator("svg[viewBox='0 0 100 100']")).toBeVisible()
})

test("the logo in 3D is the one for the theme on screen", async ({ page }) => {
  const shown = () =>
    page
      .locator("picture img")
      .first()
      .evaluate((picture: HTMLImageElement) => picture.currentSrc)
  await page.emulateMedia({ colorScheme: "dark" })
  await page.goto("/")
  await expect.poll(shown).toMatch(/letters-dark.+avif$/)
  const flat = page.locator("svg[viewBox='0 0 100 100']")
  await expect(flat).toBeHidden()

  // The phone turns light in the morning, while the app is open.
  await page.emulateMedia({ colorScheme: "light" })
  await expect.poll(shown).toMatch(/letters-light.+avif$/)
  await page.waitForLoadState("networkidle")
  await expect(flat).toBeHidden()

  await page.evaluate(() => {
    localStorage.setItem("payzo.preferences", '{"theme":"dark"}')
  })
  await page.reload()
  await expect.poll(shown).toMatch(/letters-dark.+avif$/)
})
