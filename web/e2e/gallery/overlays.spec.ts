import { expect, test } from "@playwright/test"
import { expectAccessible, expectFits, LOOKS } from "../accessibility.ts"
import { openStory } from "./story.ts"

test("a sheet closes with Escape and gives the focus back", async ({
  page,
}) => {
  await openStory(page, "sheet--open", { language: "en" })
  const sheet = page.getByRole("dialog", { name: "Which account" })
  await expect(sheet).toBeVisible()
  await page.keyboard.press("Escape")
  await expect(sheet).toBeHidden()

  const button = page.getByRole("button", { name: "Choose the account" })
  await button.focus()
  await page.keyboard.press("Enter")
  await expect(sheet).toBeVisible()
  await page.getByRole("button", { name: "Close" }).tap()
  await expect(sheet).toBeHidden()
  await expect(button).toBeFocused()
})

test("a question that can't be undone starts on the safe answer", async ({
  page,
}) => {
  await openStory(page, "dialog--destructive", { language: "en" })

  await expect(page.getByRole("alertdialog")).toHaveAccessibleName(
    "Sign out of this phone?",
  )
  await expect(page.getByRole("button", { name: "Cancel" })).toBeFocused()
})

for (const look of LOOKS) {
  test(`a message is accessible: ${look.language}, ${look.theme}`, async ({
    page,
  }) => {
    await openStory(page, "toast--toasts", look)
    await page.getByRole("button").first().tap()
    const message = page.getByText(
      look.language === "ar" ? "نُسخ رقم العملية" : "Payment number copied",
    )
    await expect(message.first()).toBeVisible()
    await expectAccessible(page)
  })
}

for (const look of LOOKS) {
  test(`a message about money is accessible and fits: ${look.language}, ${look.theme}`, async ({
    page,
  }) => {
    await openStory(page, "toast--money", look)
    const message = page.locator("[data-slot=message]")
    for (const which of [0, 1]) {
      await page.getByRole("button").nth(which).tap()
      await expect(message).toBeVisible()
      await page.keyboard.press("Shift") // the browser sees that somebody uses the keyboard,
      await message.focus() // so the message stays
      await expectAccessible(page)
      await expectFits(page)
      await page.keyboard.press("Escape")
      await expect(message).toHaveCount(0)
    }
  })
}
