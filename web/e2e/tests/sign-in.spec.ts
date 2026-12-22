import { expect, type Page, test } from "@playwright/test"
import {
  codeFor,
  newNumber,
  PIN,
  signUp,
  tapPin,
  wrongCode,
} from "../customer.ts"

const title = (page: Page) => page.getByRole("heading", { level: 1 })
const number = (page: Page) => page.getByLabel("رقم الهاتف")
const code = (page: Page) => page.getByLabel("الرمز")
const send = (page: Page) => page.getByRole("button", { name: "أرسل الرمز" })
/** What the step itself says. The line about the connection is below it. */
const status = (page: Page) => page.getByRole("main").getByRole("status")
const back = (page: Page) => page.getByRole("link", { name: "رجوع" })
const isAdult = (page: Page) =>
  page.getByRole("button", { name: "نعم، عمري 18 سنة أو أكثر" })

const NUMBER = "ما رقم هاتفك؟"
const CODE = "اكتب الرمز"
const AGE = "هل عمرك 18 سنة أو أكثر؟"
const NEW_PIN = "اختر رقماً سرياً"
const NEW_PIN_AGAIN = "أعد كتابة الرقم السري"
const PIN_ASKED = "اكتب رقمك السري"
const HOME = "أهلاً بك في بايزو"

async function askForCode(page: Page, phone: string) {
  await page.goto("/")
  await number(page).fill(phone)
  await send(page).tap()
  await expect(title(page)).toHaveText(CODE)
}

/** Up to the code, and past it. */
async function proveNumber(page: Page, phone: string) {
  await askForCode(page, phone)
  await code(page).fill(await codeFor(page.request, phone))
  await expect(title(page)).not.toHaveText(CODE)
}

async function choosePin(page: Page, pin: string, again = pin) {
  await expect(title(page)).toHaveText(NEW_PIN)
  await tapPin(page, pin)
  await expect(title(page)).toHaveText(NEW_PIN_AGAIN)
  await tapPin(page, again)
}

/** The server does what it is asked, but its answer never arrives. */
async function loseAnswer(page: Page, path: string) {
  await page.route(
    `**/api/v1${path}`,
    async (route) => {
      await route.fetch()
      await route.abort()
    },
    { times: 1 },
  )
}

test("nobody can tell from the screen whether a number has an account", async ({
  page,
  browser,
}) => {
  const phones = [newNumber(), await signUp(await browser.newPage())]
  const seen = []
  for (const phone of phones) {
    await askForCode(page, phone)
    await code(page).fill(wrongCode(await codeFor(page.request, phone)))
    await expect(page.getByText("الرمز غير صحيح")).toBeVisible()
    const text = await page.getByRole("main").innerText()
    seen.push(text.replace(/\+963[\d\s]+/, "").replace(/\d:\d\d/, ""))
    await page.context().clearCookies()
  }

  expect(seen[0]).toBe(seen[1])
})

test("a number that can't have an account is explained, and corrected", async ({
  page,
}) => {
  await page.goto("/")
  await send(page).tap()
  await expect(page.getByText("اكتب رقم هاتفك.")).toBeVisible()
  await expect(number(page)).toBeFocused()

  await number(page).fill("+90 532 123 4567")
  await send(page).tap()
  await expect(page.getByText("تأكد من الرقم.")).toBeVisible()
  await expect(number(page)).toBeFocused()

  await number(page).fill(`٠${toArabic(newNumber())}`)
  await expect(page.getByText("تأكد من الرقم.")).toBeHidden()
  await page.keyboard.press("Enter")
  await expect(title(page)).toHaveText(CODE)
})

const toArabic = (digits: string) =>
  digits.replace(/\d/g, (digit) => "٠١٢٣٤٥٦٧٨٩"[Number(digit)]!)

test("whoever can't see the screen hears what each field is for", async ({
  page,
}) => {
  await askForCode(page, newNumber())
  await expect(code(page)).toBeFocused()
  await expect(code(page)).toHaveAccessibleDescription(
    /^أرسلنا رمزاً من 6 أرقام إلى \D+963/,
  )

  await back(page).tap()
  await expect(number(page)).toBeFocused()
  await expect(number(page)).toHaveAccessibleDescription(
    /^سنرسل إليه رمزاً.+ رقم سوري يبدأ بـ \D*09/,
  )

  // Somebody who was sent back here also hears why.
  await page.context().clearCookies()
  await page.goto("/sign-in/code")
  await expect(number(page)).toHaveAccessibleDescription(
    /^انتهى وقت هذه الخطوة\. ابدأ من جديد\. سنرسل إليه/,
  )
})

test("whoever taps twice gets one code", async ({ page, request }) => {
  const phone = newNumber()
  await page.goto("/")
  await number(page).fill(phone)
  // Slow enough for the second tap to come before the answer.
  await page.route("**/api/v1/sign-in/code", async (route) => {
    await page.waitForTimeout(500)
    await route.continue()
  })

  await send(page).dblclick()
  await expect(title(page)).toHaveText(CODE)

  const inbox = (await (
    await request.get("/api/v1/developer/inbox")
  ).json()) as { phone: string }[]
  expect(inbox.filter((sent) => sent.phone === `+963${phone}`)).toHaveLength(1)
})

test("a typed number can be corrected, with the app's button and with the phone's", async ({
  page,
}) => {
  const [wrong, right] = [newNumber(), newNumber()]
  await askForCode(page, wrong)

  await back(page).tap()
  await expect(title(page)).toHaveText(NUMBER)
  await expect(number(page)).toHaveValue(`+963${wrong}`)
  await number(page).fill(right)
  await send(page).tap()
  await expect(page.getByText(right.slice(-3))).toBeVisible()

  await page.goBack()
  await expect(number(page)).toHaveValue(`+963${right}`)
})

test("a wrong code can be typed again, and a new one replaces it", async ({
  page,
}) => {
  test.slow() // a new code can be asked for after half a minute
  const phone = newNumber()
  await askForCode(page, phone)
  const first = await codeFor(page.request, phone)

  await code(page).fill(wrongCode(first))
  await expect(page.getByText("الرمز غير صحيح")).toBeVisible()
  await expect(code(page)).toHaveValue("")
  await expect(code(page)).toBeFocused()

  // While they type it again, nothing is wrong yet.
  await code(page).pressSequentially("12")
  await expect(code(page)).not.toHaveAttribute("aria-invalid")
  await expect(page.getByText("اكتب أرقام الرمز كلها.")).toBeHidden()

  // The wait can be seen, second by second.
  const wait = page.getByText("يمكنك طلب رمز جديد بعد")
  await expect(wait).toContainText(/0:[0-2]\d/)
  await expect(wait).not.toHaveText(await wait.innerText())
  const another = page.getByRole("button", { name: "أرسل رمزاً جديداً" })
  await expect(another).toBeHidden()
  // A screen reader only speaks about words that change in a place it already knows.
  await expect(status(page)).toBeAttached()
  await expect(status(page)).toBeEmpty()
  await another.tap({ timeout: 40_000 })
  await expect(status(page)).toHaveText(
    "أرسلنا رمزاً جديداً. الرمز السابق لم يعد صالحاً.",
  )
  await expect(wait).toBeVisible()
  await expect(page.getByText("الرمز غير صحيح")).toBeHidden()
  await expect(code(page)).not.toHaveAttribute("aria-invalid")

  const second = await codeFor(page.request, phone)
  await code(page).fill(second)
  await expect(title(page)).toHaveText(AGE)
})

test("the fifth wrong code says at once that it takes a new one", async ({
  page,
}) => {
  const phone = newNumber()
  await askForCode(page, phone)
  const right = await codeFor(page.request, phone)
  for (let tries = 0; tries < 5; tries++) {
    await expect(page.getByText("اطلب رمزاً جديداً.")).toBeHidden()
    const answer = page.waitForResponse("**/sign-in/code/check")
    await code(page).fill(wrongCode(right))
    await answer
    await expect(code(page)).toHaveValue("")
  }

  await expect(
    page.getByText("لم يعد هذا الرمز صالحاً. اطلب رمزاً جديداً."),
  ).toBeVisible()
})

test("when a number got too many codes, the app says so and never that one was sent", async ({
  page,
  browser,
}) => {
  test.slow() // a new code can be asked for after half a minute
  const phone = newNumber()
  await askForCode(page, phone)
  const another = page.getByRole("button", { name: "أرسل رمزاً جديداً" })
  await another.waitFor({ timeout: 40_000 })
  // Other browsers ask for codes for the same number, until there are no more this hour.
  await expect(async () => {
    const other = await browser.newPage()
    const answer = await other.request.post("/api/v1/sign-in/code", {
      data: { phone },
    })
    await other.close()
    expect(answer.status()).toBe(429)
  }).toPass({ intervals: [0] })

  await another.tap()
  for (let tap = 0; tap < 2; tap++) {
    await expect(page.getByRole("alert")).toHaveText(
      /^أرسلنا رموزاً كثيرة إلى هذا الرقم\. حاول مرة أخرى بعد .+\.$/,
    )
    await expect(status(page)).toBeEmpty()
    await another.tap()
  }

  // The code they have still works.
  await code(page).fill(await codeFor(page.request, phone, { first: true }))
  await expect(title(page)).toHaveText(AGE)
})

test("part of a code isn't sent", async ({ page }) => {
  await askForCode(page, newNumber())

  await code(page).fill("123")
  await page.getByRole("button", { name: "متابعة" }).tap()

  await expect(page.getByText("اكتب أرقام الرمز كلها.")).toBeVisible()
  await expect(code(page)).toBeFocused()
})

test("loading the page again, or opening the app again, leads back to the same step", async ({
  page,
}) => {
  const phone = newNumber()
  const stays = async (at: string) => {
    await page.reload()
    await expect(title(page)).toHaveText(at)
  }

  await askForCode(page, phone)
  await stays(CODE)
  await page.goto("/pay")
  await expect(title(page)).toHaveText(CODE)

  await code(page).fill(await codeFor(page.request, phone))
  await expect(title(page)).toHaveText(AGE)
  await stays(AGE)
  await isAdult(page).tap()
  await expect(title(page)).toHaveText(NEW_PIN)
  await stays(NEW_PIN)
  await page.goto("/")
  await expect(title(page)).toHaveText(AGE)
})

test("a step can't be skipped with its address", async ({ page }) => {
  for (const step of ["code", "age", "too-young", "new-pin", "pin"]) {
    await page.goto(`/sign-in/${step}`)
    await expect(title(page)).toHaveText(NUMBER)
  }

  const phone = newNumber()
  await proveNumber(page, phone)
  await expect(title(page)).toHaveText(AGE)
  await page.goto("/sign-in/new-pin")
  await expect(title(page)).toHaveText(AGE)
})

test("somebody younger than 18 gets no account, but can correct a slip", async ({
  page,
}) => {
  await proveNumber(page, newNumber())

  await page.getByRole("link", { name: "لا، أنا أصغر" }).tap()
  await expect(title(page)).toHaveText("نراك عندما تبلغ 18 سنة")

  await page.getByRole("link", { name: "العودة إلى السؤال" }).tap()
  await isAdult(page).tap()
  await expect(title(page)).toHaveText(NEW_PIN)
})

test("a PIN that was typed differently, or is easy to guess, is chosen again", async ({
  page,
}) => {
  await proveNumber(page, newNumber())
  await isAdult(page).tap()

  await choosePin(page, PIN, "481517")
  await expect(page.getByRole("alert")).toHaveText(
    "الرقمان مختلفان. اختر رقمك السري مرة أخرى.",
  )
  await choosePin(page, "123456")
  await expect(page.getByRole("alert")).toHaveText(
    "هذا الرقم سهل التخمين. اختر رقماً آخر.",
  )
  await choosePin(page, PIN)

  await expect(title(page)).toHaveText(HOME)
})

test("after five wrong PINs, the app says how long to wait, and that it takes a new code", async ({
  page,
  browser,
}) => {
  const phone = await signUp(await browser.newPage())
  await proveNumber(page, phone)
  await expect(title(page)).toHaveText(PIN_ASKED)

  const alert = page.getByRole("alert")
  for (let tries = 0; tries < 6; tries++) {
    const answer = page.waitForResponse("**/api/v1/sign-in")
    await page.keyboard.type("135790")
    await answer
    await expect(alert).toBeVisible()
  }

  await expect(alert).toHaveText(
    /^كتبت رقماً سرياً خاطئاً مرات كثيرة\. ابدأ من جديد بعد \D?15\D? دقيقة، برمز جديد\.$/,
  )
})

test("without a connection, every step says so and can be tried again", async ({
  page,
}) => {
  const phone = newNumber()
  const offline = "تعذّر الاتصال ببايزو الآن"
  await page.goto("/")

  await number(page).fill(phone)
  await page.context().setOffline(true)
  await send(page).tap()
  await expect(page.getByText(offline)).toBeVisible()
  await expect(number(page)).toHaveValue(phone)
  // The number itself is fine.
  await expect(number(page)).not.toHaveAttribute("aria-invalid")
  await page.context().setOffline(false)
  await send(page).tap()
  await expect(title(page)).toHaveText(CODE)

  const right = await codeFor(page.request, phone)
  await page.context().setOffline(true)
  await code(page).fill(right)
  await expect(page.getByText(offline)).toBeVisible()
  await expect(code(page)).toHaveValue(right)
  await page.context().setOffline(false)
  await page.getByRole("button", { name: "متابعة" }).tap()

  await isAdult(page).tap()
  await page.context().setOffline(true)
  await choosePin(page, PIN)
  await expect(page.getByRole("alert")).toContainText(offline)
  await page.context().setOffline(false)
  await tapPin(page, PIN)
  await expect(title(page)).toHaveText(HOME)
})

test("when an answer gets lost, trying again leads to the right step", async ({
  page,
}) => {
  const phone = newNumber()
  await askForCode(page, phone)

  await loseAnswer(page, "/sign-in/code/check")
  await code(page).fill(await codeFor(page.request, phone))
  await expect(page.getByText("تعذّر الاتصال ببايزو الآن")).toBeVisible()
  await page.getByRole("button", { name: "متابعة" }).tap()
  await expect(title(page)).toHaveText(AGE)

  await isAdult(page).tap()
  await loseAnswer(page, "/sign-up")
  await choosePin(page, PIN)
  await expect(page.getByRole("alert")).toContainText("تعذّر الاتصال")
  await tapPin(page, PIN)
  await expect(title(page)).toHaveText(HOME)
})

test("a step that took too long starts again, and says why", async ({
  page,
}) => {
  const phone = newNumber()
  await askForCode(page, phone)
  const right = await codeFor(page.request, phone)

  // As if the server had forgotten this sign-in, which it does after a quarter of an hour.
  await page.context().clearCookies()
  await code(page).fill(right)

  await expect(title(page)).toHaveText(NUMBER)
  await expect(status(page)).toHaveText("انتهى وقت هذه الخطوة. ابدأ من جديد.")
})

test("a second tab follows the first", async ({ page, context }) => {
  const phone = newNumber()
  await askForCode(page, phone)
  const second = await context.newPage()
  await second.goto("/")
  await expect(title(second)).toHaveText(CODE)

  const right = await codeFor(page.request, phone)
  await code(page).fill(right)
  await expect(title(page)).toHaveText(AGE)
  await code(second).fill(right)
  await expect(title(second)).toHaveText(AGE)

  await page.bringToFront()
  await isAdult(page).tap()
  await choosePin(page, PIN)
  await expect(title(page)).toHaveText(HOME)
  await expect(title(second)).toHaveText(HOME)
})

test("the first screen says what Payzo is and who it is for", async ({
  page,
}) => {
  await page.goto("/")

  await expect(page.getByRole("main")).toContainText(
    /بايزو تطبيق لإرسال المال واستلامه بالليرة من حسابك في البنك، لمن بلغوا \D?18\D? سنة\./,
  )
})

test("on the first screen, the language can be changed", async ({ page }) => {
  await page.goto("/")
  await page.getByRole("button", { name: "English" }).tap()
  await expect(title(page)).toHaveText("What’s your phone number?")

  await page.getByRole("button", { name: "العربية" }).tap()
  await expect(title(page)).toHaveText(NUMBER)
})
