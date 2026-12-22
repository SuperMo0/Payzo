import { expect, type Page, test } from "@playwright/test"
import { openStory } from "./story.ts"

const field = (page: Page) => page.getByLabel("الرمز")

test("a code is handed over when it is complete, once", async ({ page }) => {
  await openStory(page, "code-field--code")

  await field(page).pressSequentially("48151")
  await expect(page.getByText("آخر رمز وصل: لا شيء")).toBeVisible()
  await field(page).pressSequentially("6")

  await expect(page.getByText("آخر رمز وصل: 481516")).toBeVisible()
  await expect(page.getByText("عدد المرات: 1")).toBeVisible()
})

for (const [how, text] of [
  ["in our digits", "481516"],
  ["in Arabic digits", "٤٨١٥١٦"],
  ["in Persian digits", "۴۸۱۵۱۶"],
  ["with a space", "481 516"],
  ["with the words around it", "رمزك في بايزو هو 481516."],
] as const) {
  test(`a code can be pasted ${how}`, async ({ page }) => {
    await openStory(page, "code-field--code")

    // What the browser does with a paste, and with a code that the phone fills in.
    await field(page).focus()
    await page.keyboard.insertText(text)

    await expect(page.getByText("آخر رمز وصل: 481516")).toBeVisible()
  })
}

test("the phone knows that this is a code, and offers the one that arrived", async ({
  page,
}) => {
  await openStory(page, "code-field--code")

  await expect(field(page)).toHaveAttribute("autocomplete", "one-time-code")
  await expect(field(page)).toHaveAttribute("inputmode", "numeric")
  await expect(field(page)).toHaveAttribute("type", "text")
})

test("letters are left out, and nothing comes after the sixth digit", async ({
  page,
}) => {
  await openStory(page, "code-field--code")

  await field(page).pressSequentially("4a8-1")
  await expect(field(page)).toHaveValue("481")
  await field(page).pressSequentially("51623")
  await expect(field(page)).toHaveValue("481516")
  await expect(page.getByText("عدد المرات: 1")).toBeVisible()
})

test("somebody who chose Arabic digits sees the code in them", async ({
  page,
}) => {
  await openStory(page, "code-field--code", { digits: "arabic" })

  await field(page).pressSequentially("481516")

  await expect(field(page)).toHaveValue("٤٨١٥١٦")
  await expect(page.getByText("آخر رمز وصل: 481516")).toBeVisible()
})
