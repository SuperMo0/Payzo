import { expect, type Locator, test } from "@playwright/test"
import { openStory } from "./story.ts"

test("while something is being sent, neither a tap nor Enter sends it again", async ({
  page,
}) => {
  await openStory(page, "button--sending", { language: "en" })
  const send = page.getByRole("button", { name: "Send" })
  await expect(send).toBeDisabled()

  await page.getByLabel("Note").fill("Friday lunch")
  await send.tap()
  await expect(send).toHaveAttribute("aria-busy", "true")
  await send.tap({ force: true })
  await send.press("Enter")
  await page.getByLabel("Note").press("Enter")

  await expect(send).toBeEnabled()
  await expect(page.getByText("Times sent: 1")).toBeVisible()
})

/** Taps a point of the field and says which character is there. */
async function characterAt(field: Locator, fromTheRight: number) {
  const { width, height } = (await field.boundingBox())!
  await field.tap({ position: { x: width - fromTheRight, y: height / 2 } })
  return field.evaluate((input: HTMLInputElement) => input.selectionStart!)
}

test("a phone number typed with Arabic digits reads from left to right, and is accepted", async ({
  page,
}) => {
  await openStory(page, "form-field--fields")
  const phone = page.getByLabel("رقم الهاتف")
  await phone.fill("٠٩٤٤ ١٢٣ ٤٥٦")

  // The number ends at the right side of the field, so its last three digits are there.
  expect(await characterAt(phone, 30)).toBeGreaterThan("٠٩٤٤ ١٢٣".length)

  await page.getByRole("button", { name: "متابعة" }).tap()
  await expect(page.getByText("رقم سوري يبدأ بـ 09")).toBeVisible()
  await phone.fill("٠٩٤٤ ١٢٣")
  await page.getByRole("button", { name: "متابعة" }).tap()
  await expect(page.getByText("اكتب رقماً سورياً من عشر خانات")).toBeVisible()
})

test("a switch changes with a tap on its words and with the space bar, and not while it is busy", async ({
  page,
}) => {
  await openStory(page, "switch--switches", { language: "en" })
  const here = page.getByRole("switch", { name: "Notifications from Payzo" })
  await expect(here).not.toBeChecked()
  await expect(here).toHaveAccessibleDescription(/when money arrives/)
  await page.getByText("Payzo tells you when money arrives").tap()
  await expect(here).toBeChecked()
  await here.press("Space")
  await expect(here).not.toBeChecked()
  await expect(
    page.getByRole("switch", { name: "Send receipts" }),
  ).toBeChecked()

  await openStory(page, "switch--busy", { language: "en" })
  await expect(here).toHaveAttribute("aria-busy", "true")
  await here.tap()
  await here.press("Space")
  await page.getByText("Notifications from Payzo").tap()
  await expect(here).toHaveAccessibleDescription("Times: 0")
  await expect(here).toBeFocused()
})
