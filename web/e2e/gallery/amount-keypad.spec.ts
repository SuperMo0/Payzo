import { expect, test } from "@playwright/test"
import { openStory } from "./story.ts"

test("an amount can be typed with one thumb on a small phone", async ({
  page,
}) => {
  await openStory(page, "amount-keypad--empty", { language: "en" })
  const amount = page.getByRole("status")
  await expect(amount).toHaveText("0lira")

  for (const key of ["1", "2", "5", "0", "Decimal point", "5"])
    await page.getByRole("button", { name: key, exact: true }).tap()
  await expect(amount).toHaveText("1,250.5lira")
  await page.getByRole("button", { name: "Delete last digit" }).tap()
  await page.getByRole("button", { name: "Delete last digit" }).tap()
  await expect(amount).toHaveText("1,250lira")

  // The amount, the keys and the main action are all in sight, and the keys are easy to hit.
  await expect(page.getByRole("button", { name: "Continue" })).toBeInViewport({
    ratio: 1,
  })
  await expect(page.getByText("How much")).toBeInViewport({ ratio: 1 })
  for (const key of await page.getByRole("group").getByRole("button").all()) {
    const { width, height } = (await key.boundingBox())!
    expect(Math.min(width, height)).toBeGreaterThanOrEqual(48)
  }
})

test("an amount can be typed on a keyboard, in either kind of digits", async ({
  page,
}) => {
  await openStory(page, "amount-keypad--empty", { language: "en" })
  const amount = page.getByRole("status")
  await page.keyboard.press("Tab")
  await expect(page.getByRole("button", { name: "1" })).toBeFocused()

  await page.keyboard.type("12.5")
  await expect(amount).toHaveText("12.5lira")
  await page.keyboard.press("Backspace")
  await page.keyboard.press("Backspace")
  // Playwright's keyboard has no Arabic keys, so send what a phone with an Arabic keyboard does.
  for (const key of "٣٤٫٧")
    await page.getByRole("group").dispatchEvent("keydown", { key })
  await expect(amount).toHaveText("1,234.7lira")
})
