import { expect, type Page, test } from "@playwright/test"
import {
  codeFor,
  FIRST_SCREEN,
  linkOnScreen,
  lockOnServer,
  newNumber,
  PIN,
  signUp,
  start,
  tapPin,
} from "../customer.ts"
import { codeOf, drawCode } from "../codes.ts"
import {
  button,
  endsWith,
  pinIsWanted,
  somebodyElse,
  tapKeys,
  upToPin,
  withBank,
} from "../paying.ts"
import { dayOf } from "../payments.ts"

// The journeys that matter most. They also run in the engine of Safari, which every iPhone uses.

const title = (page: Page) => page.getByRole("heading", { level: 1 })

/** From the first screen up to the step after the code. */
async function proveNumber(page: Page, number: string) {
  await expect(title(page)).toHaveText(FIRST_SCREEN)
  await start(page)
  await expect(title(page)).toHaveText("ما رقم هاتفك؟")
  await expect(page.getByRole("navigation")).toBeHidden()
  await page.getByLabel("رقم الهاتف").fill(number)
  await page.getByRole("button", { name: "أرسل الرمز" }).tap()

  await expect(title(page)).toHaveText("اكتب الرمز")
  await expect(page.getByText(number.slice(-3))).toBeVisible()
  const code = page.getByLabel("الرمز")
  await expect(code).toBeFocused()
  // Nobody has to look for a button: the last digit is enough.
  await code.pressSequentially(await codeFor(page.request, number.slice(1)))
}

test("a new person signs up, signs out, and signs in again", async ({
  page,
}) => {
  const number = `0${newNumber()}`

  await page.goto("/")
  await proveNumber(page, number)
  await expect(title(page)).toHaveText("هل عمرك 18 سنة أو أكثر؟")
  await page.getByRole("button", { name: "نعم، عمري 18 سنة أو أكثر" }).tap()
  await expect(title(page)).toHaveText("اختر رقماً سرياً")
  await tapPin(page)
  await expect(title(page)).toHaveText("أعد كتابة الرقم السري")
  await tapPin(page)

  await expect(title(page)).toHaveText("أهلاً بك في بايزو")
  await expect(page).toHaveURL("/")
  await expect(page.getByRole("navigation").getByRole("link")).toHaveCount(5)

  await page.getByRole("link", { name: "ملفي" }).tap()
  const myNumber = page.getByRole("img", {
    name: `رقم ينتهي بـ ${number.slice(-3)}`,
  })
  await expect(myNumber).toHaveText(/^\D+963\D+•••\D•••\D+\d{3}\D+$/)
  await page.reload()
  await expect(myNumber).toBeVisible()

  await page.getByRole("button", { name: "تسجيل الخروج" }).tap()
  const question = page.getByRole("alertdialog")
  await question.getByRole("button", { name: "تسجيل الخروج" }).tap()

  await proveNumber(page, number)
  await expect(title(page)).toHaveText("اكتب رقمك السري")
  await tapPin(page, "135790")
  await expect(page.getByRole("alert")).toHaveText(
    "الرقم السري غير صحيح. حاول مرة أخرى.",
  )
  await tapPin(page, PIN)
  await expect(title(page)).toHaveText("أهلاً بك في بايزو")
})

test("a person unlocks the app with their PIN, and changes it", async ({
  page,
}) => {
  const newPin = "730264"
  const number = await signUp(page)
  const lockScreen = page.getByRole("heading", {
    name: "اكتب رقمك السري لفتح بايزو",
  })
  await page.goto("/me")
  await expect(title(page)).toHaveText("ملفي")

  lockOnServer(number)
  await page.reload()
  await expect(lockScreen).toBeVisible()
  await expect(page.getByRole("navigation")).toBeHidden()
  await tapPin(page, "135790")
  await expect(page.getByRole("alert")).toHaveText(
    "الرقم السري غير صحيح. حاول مرة أخرى.",
  )
  await tapPin(page)
  await expect(title(page)).toHaveText("ملفي")

  await page.getByRole("link", { name: "تغيير الرقم السري" }).tap()
  await expect(title(page)).toHaveText("اكتب رقمك السري")
  await tapPin(page)
  await expect(title(page)).toHaveText("اختر رقماً سرياً جديداً")
  await tapPin(page, newPin)
  await expect(title(page)).toHaveText("أعد كتابة الرقم السري")
  await tapPin(page, newPin)
  await expect(title(page)).toHaveText("تغيّر رقمك السري")
  await page.getByRole("link", { name: "العودة إلى ملفي" }).tap()

  lockOnServer(number)
  await page.goto("/")
  await expect(lockScreen).toBeVisible()
  await tapPin(page)
  await expect(page.getByRole("alert")).toBeVisible()
  await tapPin(page, newPin)
  await expect(title(page)).toHaveText("أهلاً بك في بايزو")
})

test("a person links accounts at two banks, sees their name and balance, chooses where money arrives and removes one", async ({
  page,
}) => {
  await signUp(page)
  await page.goto("/")
  await expect(page.getByRole("listitem")).toHaveCount(5) // only the tabs

  await linkOnScreen(page)
  await expect(page).toHaveURL("/")
  await expect(title(page)).toHaveText(
    /^أهلاً \S+ (الغيمة|القمر|النجمة|الوردة|النهر|الجبل) \S+$/,
  )
  const balance = page.locator("[data-slot=amount]")
  await expect(balance).toHaveText("250,000 ل.س")
  await expect(
    page.getByText("رصيدك في بنك الياسمين التجريبي، الآن"),
  ).toBeVisible()
  const list = (name: string) =>
    page
      .locator("[data-slot=card]")
      .filter({ has: page.getByRole("heading", { name }) })
      .getByRole("listitem")
  await expect(page.getByText("لا توجد حركات بعد")).toBeVisible()

  await linkOnScreen(page, "بنك الغيمة التجريبي")
  await expect(list("حساباتك الأخرى")).toHaveText([/^بنك الغيمة/])
  await page.reload()
  await expect(balance).toHaveText("250,000 ل.س")
  await expect(list("حساباتك الأخرى")).toHaveText([
    /^بنك الغيمة التجريبي.*ينتهي بـ \d{4}بنكك لا يعرض لنا رصيدك$/,
  ])
  await expect(page.getByText("تم ربط حسابك.")).toBeHidden()

  // Money arrives in the first one, until they say something else in Me.
  const receives = "لاستلام المال"
  await expect(page.getByText(receives)).toBeVisible()
  await page.getByRole("link", { name: "ملفي" }).tap()
  await page.getByRole("link", { name: "بنك الغيمة" }).tap()
  await page.getByRole("button", { name: "استلم المال هنا" }).tap()
  await expect(title(page)).toHaveText("اكتب رقمك السري")
  await tapPin(page)
  await expect(title(page)).toHaveText("تغيّر حساب استلام المال")
  await page.getByRole("link", { name: "العودة إلى ملفي" }).tap()
  await expect(page.getByRole("link", { name: "بنك الغيمة" })).toContainText(
    receives,
  )
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await expect(
    page.getByText("تجد رصيدك لدى بنك الغيمة التجريبي مباشرةً."),
  ).toBeVisible()
  await expect(list("حساباتك الأخرى")).toHaveText([
    /^بنك الياسمين.*250,000 ل\.س$/,
  ])
  await page.getByRole("link", { name: "ملفي" }).tap()

  // Whoever takes that account away again says first which other one takes its place.
  await page.getByRole("link", { name: "بنك الغيمة" }).tap()
  await page.getByRole("button", { name: "إزالة الحساب" }).tap()
  await expect(title(page)).toHaveText("أين تستلم المال بعد ذلك؟")
  await page.getByRole("button", { name: "بنك الياسمين" }).tap()
  await tapPin(page)
  await expect(title(page)).toHaveText("أُزيل الحساب")
  await expect(
    page.getByText("يصل ما يُرسل إليك إلى بنك الياسمين"),
  ).toBeVisible()
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await expect(
    page.getByText("رصيدك في بنك الياسمين التجريبي، الآن"),
  ).toBeVisible()
  await expect(balance).toHaveText("250,000 ل.س")
  await expect(list("حساباتك الأخرى")).toHaveCount(0)
  await expect(page.getByText(receives)).toBeHidden() // there is only one
})

test("a person sends lira to a phone number, and both see that it has arrived", async ({
  page,
  browser,
}) => {
  test.slow() // two people, and a bank for each
  const other = await somebodyElse(browser)
  const { name } = await withBank(page)

  await upToPin(page, other, "1250.5")
  await expect(title(page)).toHaveText(`إلى${other.name}`)
  // Whoever can't see the page hears all of it before they approve.
  const pad = page.getByRole("group", { name: "اكتب رقمك السري" })
  await expect(pad).toBeFocused()
  await expect(pad).toHaveAccessibleDescription(
    new RegExp(`${other.name}.*1,250\\.50.*بنك الياسمين التجريبي.*بلا رسوم`),
  )
  await tapPin(page)

  await endsWith(page, "وصلت!")
  await expect(page.getByRole("navigation")).toBeHidden()
  await expect(page.getByRole("main")).toContainText(other.name)
  await button(page, "مشاركة الإيصال").tap()
  await expect(page.getByRole("dialog").getByRole("img")).toHaveAccessibleName(
    new RegExp(`وصلت.*1,250\\.50.*إلى: ${other.name}\\. من: ${name}`),
  )
  await button(page, "إغلاق").tap()
  await page.getByRole("link", { name: "تم", exact: true }).tap()

  const amounts = page.locator("[data-slot=amount]")
  await expect(amounts).toHaveText(["248,749.50 ل.س", /1,250\.50/])
  await page.getByRole("link", { name: other.name }).tap()
  await expect(title(page)).toHaveText("وصلت")
  await expect(page.getByText(`المال عند ${other.name}.`)).toBeVisible()

  // The next time, their name is enough.
  await page.goto("/pay")
  await page.getByRole("link", { name: other.name }).tap()
  await tapKeys(page, "750")
  await page.getByRole("link", { name: "أضف ملاحظة" }).tap()
  await page.getByRole("textbox").fill("والباقي")
  await button(page, "حفظ").tap()
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await expect(page.getByText("والباقي")).toBeVisible()
  await tapPin(page)
  await endsWith(page, "وصلت!")

  await other.page.goto("/")
  await expect(other.page.locator("[data-slot=amount]")).toHaveText([
    "252,000.50 ل.س",
    /\+.*750/,
    /\+.*1,250\.50/,
  ])
  await other.page.getByRole("link", { name: "الحركات" }).tap()
  const today = dayOf(other.page, "اليوم")
  await expect(today.getByRole("listitem")).toHaveCount(2)
  await today.getByRole("link").first().tap()
  await expect(title(other.page)).toHaveText(
    new RegExp(`^وصلتك من\\s*${name}$`),
  )
  await expect(other.page.getByRole("main")).toContainText("والباقي")
  await expect(button(other.page, "مشاركة الإيصال")).toBeHidden()
})

test("a person gets the picture of somebody's code in a chat, and pays them", async ({
  page,
  browser,
}) => {
  test.slow() // two people, and a bank for each
  const other = await somebodyElse(browser)
  // As large as from a good camera, so the app makes it smaller first.
  const theirs = drawCode(await codeOf(other.page), 64)
  await withBank(page)

  // This also shows that Safari's engine lets the reader run, which has a policy of its own (web/Caddyfile). It has no reader itself.
  await page.getByRole("link", { name: "مسح" }).tap()
  await expect(title(page)).toHaveText("مسح الرمز")
  await page
    .getByLabel("من صورة")
    .setInputFiles({ name: "code.png", mimeType: "image/png", buffer: theirs })

  await expect(page.getByRole("status").getByText(other.name)).toBeVisible({
    timeout: 15_000,
  })
  await button(page, "متابعة").tap()
  await expect(title(page)).toHaveText(`إلى${other.name}`)
  await tapKeys(page, "300")
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await tapPin(page)
  await endsWith(page, "وصلت!")
})
