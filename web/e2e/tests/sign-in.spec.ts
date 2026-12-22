import { expect, type Page, test } from "@playwright/test"
import { codeFor, newNumber, PIN, signUp } from "../customer.ts"

const title = (page: Page) => page.getByRole("heading", { level: 1 })
const number = (page: Page) => page.getByLabel("رقم الهاتف")
const code = (page: Page) => page.getByLabel("الرمز")
const send = (page: Page) => page.getByRole("button", { name: "أرسل الرمز" })

async function askForCode(page: Page, phone: string) {
  await page.goto("/")
  await number(page).fill(phone)
  await send(page).tap()
  await expect(title(page)).toHaveText("اكتب الرمز")
}

/** Up to the code, and past it. */
async function proveNumber(page: Page, phone: string) {
  await askForCode(page, phone)
  await code(page).fill(await codeFor(page.request, phone))
}

async function tapPin(page: Page, pin: string) {
  for (const digit of pin)
    await page.getByRole("button", { name: digit, exact: true }).tap()
}

const isAdult = (page: Page) =>
  page.getByRole("button", { name: "نعم، عمري 18 سنة أو أكثر" })

const expectHome = async (page: Page) => {
  await expect(title(page)).toHaveText("أهلاً بك في بايزو")
  await expect(page).toHaveURL("/")
}

test("a new person signs up with their number, a code, their age and a PIN", async ({
  page,
}) => {
  const phone = newNumber()

  await page.goto("/")
  await expect(title(page)).toHaveText("ما رقم هاتفك؟")
  await expect(page.getByRole("navigation")).toBeHidden()
  await number(page).fill(`0${phone}`)
  await send(page).tap()

  await expect(title(page)).toHaveText("اكتب الرمز")
  await expect(page.getByText(phone.slice(-3))).toBeVisible()
  await expect(code(page)).toBeFocused()
  // Nobody has to look for a button: the last digit is enough.
  await code(page).pressSequentially(await codeFor(page.request, phone))

  await expect(title(page)).toHaveText("هل عمرك 18 سنة أو أكثر؟")
  await isAdult(page).tap()
  await expect(title(page)).toHaveText("اختر رقماً سرياً")
  await tapPin(page, PIN)
  await expect(title(page)).toHaveText("أعد كتابة الرقم السري")
  await tapPin(page, PIN)

  await expectHome(page)
  await expect(page.getByRole("navigation").getByRole("link")).toHaveCount(5)
  await page.getByRole("link", { name: "ملفي" }).tap()
  const hidden = page.getByRole("img", {
    name: `رقم ينتهي بـ ${phone.slice(-3)}`,
  })
  await expect(hidden).toHaveText(/^\D+963\D+•••\D•••\D+\d{3}\D+$/)

  await page.reload()
  await expect(title(page)).toHaveText("ملفي")
})

test("somebody with an account signs in with their number, a code and their PIN", async ({
  page,
  browser,
}) => {
  const anotherPhone = await browser.newPage()
  const phone = await signUp(anotherPhone)

  await proveNumber(page, phone)
  await expect(title(page)).toHaveText("اكتب رقمك السري")
  await tapPin(page, "135790")
  await expect(page.getByRole("alert")).toHaveText(
    "الرقم السري غير صحيح. حاول مرة أخرى.",
  )
  await tapPin(page, PIN)

  await expectHome(page)
})
