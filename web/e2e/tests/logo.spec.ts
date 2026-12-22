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
