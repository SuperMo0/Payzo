import { expect, test } from "@playwright/test"
import { openStory } from "./story.ts"

test("an amount can be typed with one thumb on a small phone", async ({
  page,
}) => {
  await openStory(page, "amount-keypad--empty", { language: "en" })
  const amount = page.getByRole("status")
  await expect(amount).toHaveText("0 SYP")

  for (const key of ["1", "2", "5", "0", "Decimal point", "5"])
    await page.getByRole("button", { name: key, exact: true }).tap()
  await expect(amount).toHaveText("1,250.5 SYP")
  await page.getByRole("button", { name: "Delete last digit" }).tap()
  await page.getByRole("button", { name: "Delete last digit" }).tap()
  await expect(amount).toHaveText("1,250 SYP")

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
  await expect(amount).toHaveText("12.5 SYP")
  await page.keyboard.press("Backspace")
  await page.keyboard.press("Backspace")
  // Playwright's keyboard has no Arabic keys, so send what a phone with an Arabic keyboard does.
  for (const key of "٣٤٫٧")
    await page.getByRole("group").dispatchEvent("keydown", { key })
  await expect(amount).toHaveText("1,234.7 SYP")
})

test("a comma groups the digits, and is never the decimal point", async ({
  page,
}) => {
  const amount = page.getByRole("status")
  await openStory(page, "amount-keypad--empty", { language: "en" })
  await page.keyboard.press("Tab")
  await page.keyboard.type("1,250.50")
  await expect(amount).toHaveText("1,250.50 SYP")

  await openStory(page, "amount-keypad--empty", { language: "en" })
  for (const key of "١٬٢٥٠٫٥٠")
    await page.getByRole("group").dispatchEvent("keydown", { key })
  await expect(amount).toHaveText("1,250.50 SYP")
})

test("a key that is held down types one digit, but goes on deleting", async ({
  page,
}) => {
  await openStory(page, "amount-keypad--empty", { language: "en" })
  const amount = page.getByRole("status")
  await page.keyboard.press("Tab")
  // Playwright holds a key down when it is pressed again without letting go.
  for (let time = 0; time < 5; time++) await page.keyboard.down("7")
  await page.keyboard.up("7")
  await expect(amount).toHaveText("7 SYP")

  await page.keyboard.type("531")
  for (let time = 0; time < 3; time++) await page.keyboard.down("Backspace")
  await expect(amount).toHaveText("7 SYP")
})

test("more than the balance can't be sent", async ({ page }) => {
  await openStory(page, "amount-keypad--too-much", { language: "en" })

  await expect(page.getByRole("alert")).toHaveText(
    "That’s more than your bank balance.",
  )
  await expect(page.getByRole("button", { name: "Continue" })).toBeDisabled()
})

test("what stands above and below an amount belongs to it", async ({
  page,
}) => {
  await openStory(page, "amount-keypad--to-somebody", { language: "en" })
  const keys = page.getByRole("group", { name: "Amount" })
  await expect(keys.getByRole("heading", { level: 1 })).toHaveText(
    "To Sara Haddad",
  )
  await expect(keys).toHaveAccessibleDescription("To Sara Haddad")
  await expect(keys).toContainText("From your account at Jasmine Bank")

  await page.keyboard.press("Tab")
  await page.keyboard.type("1250.5")
  await expect(page.getByRole("status")).toHaveText("1,250.5 SYP")
})

test("a phone number has a key for pasting where an amount has its point", async ({
  page,
}) => {
  await openStory(page, "phone-keypad--somebody-else", {
    language: "en",
    digits: "arabic",
  })
  const typed = page.getByRole("status")
  await expect(typed).toHaveText("٠٩٤٤ ••• •••")
  await page.keyboard.press("Tab")
  await page.keyboard.type("1.2")
  await expect(typed).toHaveText("٠٩٤٤ ١٢• •••") // no point in a number
  // Every digit stays as it was pasted, also the country's code and one too many.
  await page.getByRole("button", { name: "Paste" }).tap()
  await expect(typed).toHaveText("+٩٦٣ ٩٣٣ ١٢٣ ٤٥٦")
  await page.keyboard.type("7")
  await expect(typed).toHaveText("+٩٦٣ ٩٣٣ ١٢٣ ٤٥٦ ٧")
  for (const left of ["+٩٦٣ ٩٣٣ ١٢٣ ٤٥٦", "+٩٦٣ ٩٣٣ ١٢٣ ٤٥•"]) {
    await page.getByRole("button", { name: "Delete last digit" }).tap()
    await expect(typed).toHaveText(left)
  }
})
