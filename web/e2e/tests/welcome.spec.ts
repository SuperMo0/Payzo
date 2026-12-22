import { expect } from "@playwright/test"
import { test } from "../customer.ts"

test("the app opens in Arabic, right to left, with a message from the server", async ({
  page,
}) => {
  await page.goto("/")

  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible()
  const html = page.locator("html")
  await expect(html).toHaveAttribute("lang", "ar")
  await expect(html).toHaveCSS("direction", "rtl")
})
