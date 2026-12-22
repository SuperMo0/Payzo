import { expect, test } from "@playwright/test"

test("Home shows the logo in the language of the app", async ({ page }) => {
  await page.goto("/")
  await expect(page.getByRole("img", { name: "بايزو" })).toBeVisible()

  await page.getByRole("link", { name: "ملفي" }).tap()
  await page.getByLabel("English").check()
  await page.getByRole("link", { name: "Home" }).tap()

  await expect(page.getByRole("img", { name: "Payzo" })).toBeVisible()
})
