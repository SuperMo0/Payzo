import { expect, type Page, test } from "@playwright/test"
import { openStory } from "./story.ts"

const tap = async (page: Page, digits: string) => {
  for (const digit of digits)
    await page.getByRole("button", { name: digit, exact: true }).tap()
}

test("a wrong PIN is refused, and can be tried again straight away", async ({
  page,
}) => {
  await openStory(page, "pin-pad--pin")

  await tap(page, "111111")
  await expect(page.getByRole("alert")).toHaveText(
    "الرقم السري غير صحيح. حاول مرة أخرى.",
  )
  await tap(page, "24689")
  await expect(page.getByRole("alert")).toBeHidden()
  await page.getByRole("button", { name: "حذف آخر رقم" }).tap()
  await tap(page, "01")

  await expect(page.getByText("الرقم السري صحيح")).toBeVisible()
})

test("a PIN can be typed on a keyboard", async ({ page }) => {
  await openStory(page, "pin-pad--pin")
  await page.keyboard.press("Tab")
  await page.keyboard.type("246801")

  await expect(page.getByText("الرقم السري صحيح")).toBeVisible()
})

test("a screen reader hears how many digits there are, never which", async ({
  page,
}) => {
  await openStory(page, "pin-pad--pin")

  await tap(page, "739")
  await expect(page.getByRole("status")).toHaveText("أدخلت 3 من 6")
  await expect(page.locator("input")).toHaveCount(0)
  // Whatever was typed, the page is exactly the same.
  const after739 = await page.locator("body").innerHTML()
  for (let digit = 0; digit < 3; digit++) await page.keyboard.press("Backspace")
  await expect(page.getByRole("status")).toBeEmpty()
  await page.keyboard.type("558")
  await expect(page.getByRole("status")).toHaveText("أدخلت 3 من 6")
  expect(await page.locator("body").innerHTML()).toBe(after739)
})
