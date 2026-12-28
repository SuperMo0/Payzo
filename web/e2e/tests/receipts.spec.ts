import { randomBytes } from "node:crypto"
import { expect, type Page } from "@playwright/test"
import {
  expectAccessible,
  expectFits,
  expectFocusInSight,
  expectOneSignal,
  LOOKS,
} from "../accessibility.ts"
import { refuse, tapPin, test, wrongCode } from "../customer.ts"
import { codeFrom } from "../inbox.ts"
import { addFaceId } from "../passkeys.ts"
import { onServer } from "../push.ts"

const PAGE = "/me/notifications"
const EMAIL = "**/api/v1/notifications/email"
const NOTHING =
  "لم يصلك شيء؟ ابحث في البريد غير المرغوب فيه، أو حاول مرة أخرى غداً."

const title = (page: Page) => page.getByRole("heading", { level: 1 })
const button = (page: Page, name: string) =>
  page.getByRole("button", { name, exact: true })
const main = (page: Page) => page.getByRole("main")
/** Everything about email on the page. */
const receipts = (page: Page) =>
  page.getByRole("region", { name: "الإيصالات بالبريد الإلكتروني" })
/** What has just worked. How it stands with a code is another one, below it. */
const news = (page: Page) => receipts(page).getByRole("status").first()
const code = (page: Page) => page.getByLabel("الرمز")
const receiptsSwitch = (page: Page) =>
  page.getByRole("switch", { name: "إرسال الإيصالات" })

const newAddress = () =>
  `somebody-${randomBytes(6).toString("hex")}@mail.example`

/** From the page to the PIN that approves this address. */
async function typeAddress(page: Page, address: string, through: string) {
  await receipts(page).getByRole("button", { name: through }).tap()
  await expect(title(page)).toHaveText("ما بريدك الإلكتروني؟")
  await page.getByLabel("البريد الإلكتروني").fill(address)
  await button(page, "متابعة").tap()
}

const pinIsWanted = (page: Page, address: string) =>
  expect(
    page.getByRole("group", { name: "اكتب رقمك السري" }),
    address,
  ).toBeVisible()

/** Adds an address with the PIN, and stays where the code is wanted. */
async function add(
  page: Page,
  address: string,
  through = "أضف بريدك الإلكتروني",
) {
  await typeAddress(page, address, through)
  await pinIsWanted(page, address)
  await tapPin(page)
  await expect(code(page)).toBeFocused()
}

test("somebody adds an address with their PIN and the code from there, switches receipts off, and takes it away", async ({
  page,
  request,
}) => {
  const address = newAddress()
  await page.goto(PAGE)
  await typeAddress(page, address, "أضف بريدك الإلكتروني")
  await pinIsWanted(page, address)
  await expect(page.getByText(address)).toBeVisible() // what the PIN is for
  await tapPin(page)

  // The field is there at once, and so is what to do if nothing comes.
  await expect(code(page)).toBeFocused()
  await expect(receipts(page)).toContainText(address)
  await expect(receipts(page)).toContainText(NOTHING)
  await expect(receiptsSwitch(page)).toBeHidden() // nothing goes there yet
  const sent = await codeFrom(request, address)
  await code(page).fill(wrongCode(sent))
  await expect(receipts(page)).toContainText("الرمز غير صحيح")
  await expect(news(page)).toBeEmpty() // and nothing that sounds like a yes
  await expect(receiptsSwitch(page)).toBeHidden()
  expect((await onServer(page)).email).toBeNull()
  await code(page).fill(sent)

  await expect(news(page)).toHaveText(
    "تم تأكيد عنوانك. من الآن نرسل إيصالاتك إليه.",
  )
  await expect(receiptsSwitch(page)).toBeChecked()
  await expect(code(page)).toBeHidden()
  await receiptsSwitch(page).tap()
  await expect(receiptsSwitch(page)).not.toBeChecked()
  await expect
    .poll(async () => (await onServer(page)).email)
    .toMatchObject({ address, getsReceipts: false })

  await button(page, "إزالة العنوان").tap()
  await page
    .getByRole("alertdialog")
    .getByRole("button", { name: "إزالة العنوان" })
    .tap()
  await expect(button(page, "أضف بريدك الإلكتروني")).toBeVisible()
  expect((await onServer(page)).email).toBeNull()
})

test("another address waits for its code while receipts go on to the old one", async ({
  page,
  request,
}) => {
  const [first, second] = [newAddress(), newAddress()]
  await page.goto(PAGE)
  // The server counts by the minutes of the clock, and both codes have to be asked for in the same one.
  const leftOfMinute = 60_000 - (Date.now() % 60_000)
  if (leftOfMinute < 10_000) await page.waitForTimeout(leftOfMinute)
  await add(page, first)
  await code(page).fill(await codeFrom(request, first))
  await expect(receiptsSwitch(page)).toBeChecked()

  // One code a minute, and nobody waits for that here. The refusal says how long.
  await typeAddress(page, second, "تغيير العنوان")
  await tapPin(page)
  await expect(page.getByRole("alert")).toContainText(
    "لا يمكننا إرسال رمز آخر الآن",
  )
  await expect(page.getByLabel("البريد الإلكتروني")).toHaveValue(second)

  // As if that minute were over. The app asks twice, and the test may be further by then. So this ends without taking the route away.
  let isSo = true
  await page.route("**/api/v1/notifications", async (route) => {
    if (!isSo) return route.fallback()
    const answer = await route.fetch()
    await route.fulfill({
      json: {
        ...((await answer.json()) as object),
        newEmail: { address: second, code: "sent", askAgainInSeconds: 0 },
      },
    })
  })
  await page.goto(PAGE)
  await expect(receipts(page)).toContainText(first)
  await expect(receipts(page)).toContainText(second)
  await expect(receiptsSwitch(page)).toBeChecked()

  const removed = page.waitForRequest("**/api/v1/notifications/email/new")
  isSo = false
  await expect(button(page, "إلغاء هذا العنوان")).toBeHidden() // there are two, so it says which one
  await button(page, "إلغاء العنوان الجديد").tap()
  expect((await removed).method()).toBe("DELETE")
  await expect(receipts(page)).not.toContainText(second)
  await expect(receipts(page)).toContainText(first)
})

test("Face ID approves an address too, and exactly that one", async ({
  page,
}) => {
  await addFaceId(page)
  await page.goto("/me/face-id")
  await button(page, "تفعيل").tap()
  await tapPin(page)
  await expect(page).toHaveURL("/me")

  const address = newAddress()
  await page.goto(PAGE)
  await typeAddress(page, address, "أضف بريدك الإلكتروني")
  await expect(title(page)).toContainText(address)
  await button(page, "استخدم بصمة الوجه أو الإصبع").tap()
  await expect(code(page)).toBeFocused()
  expect((await onServer(page)).newEmail).toMatchObject({ address })
})

test("a slip in the address is said before anybody types a PIN, and one that only Payzo sees brings them back to it", async ({
  page,
}) => {
  await page.goto(PAGE)
  await typeAddress(page, "lama", "أضف بريدك الإلكتروني")
  const field = page.getByLabel("البريد الإلكتروني")
  await expect(field).toBeFocused()
  await expect(field).toHaveAttribute("aria-invalid", "true")
  await expect(page.getByText("تحقق من العنوان")).toBeVisible()

  await field.fill("لمى@mail.example")
  await button(page, "متابعة").tap()
  await tapPin(page)
  await expect(page.getByText("تحقق من العنوان")).toBeVisible()
  await expect(field).toHaveValue("لمى@mail.example")

  // An Arabic keyboard has digits of its own, and leaves a space behind.
  const address = newAddress()
  await field.fill(
    ` ${address.replace(/\d/g, (digit) => "٠١٢٣٤٥٦٧٨٩"[Number(digit)]!)} `,
  )
  await button(page, "متابعة").tap()
  await expect(page.getByText(address)).toBeVisible()
  await tapPin(page)
  await expect(code(page)).toBeFocused()
  expect((await onServer(page)).newEmail).toMatchObject({ address })
})

test("an answer that gets lost after the PIN costs nobody a second code", async ({
  page,
}) => {
  const address = newAddress()
  await page.goto(PAGE)
  await typeAddress(page, address, "أضف بريدك الإلكتروني")
  await page.route(
    EMAIL,
    async (route) => {
      await route.fetch()
      await route.abort()
    },
    { times: 1 },
  )
  await tapPin(page)
  await expect(code(page)).toBeFocused()
  await expect(receipts(page)).toContainText(address)
})

test("the way back leads to the address as it was typed, and then to the page", async ({
  page,
}) => {
  const address = newAddress()
  await page.goto(PAGE)
  await typeAddress(page, address, "أضف بريدك الإلكتروني")
  await pinIsWanted(page, address)
  const back = page.getByRole("button", { name: "رجوع" })

  await back.tap()
  await expect(title(page)).toHaveText("ما بريدك الإلكتروني؟")
  const field = page.getByLabel("البريد الإلكتروني")
  await expect(field).toHaveValue(address)
  await expect(field).toBeFocused()

  await back.press("Enter")
  await expect(title(page)).toHaveText("الإشعارات والإيصالات")
  await expect(main(page)).toBeFocused()
  await expect(page).toHaveURL(PAGE)
  expect((await onServer(page)).newEmail).toBeNull()
})

/** Answers in the server's place. */
const show = (page: Page, change: object) =>
  page.route("**/api/v1/notifications", (route) =>
    route.fulfill({
      json: {
        ...{ moneyReceived: true, moneyReturned: true, isOnHere: false },
        ...{ pushKey: "", language: "ar", email: null, newEmail: null },
        ...change,
      },
    }),
  )

const ADDRESS = "lama.haddad@mail.example"
const waiting = (code: string, askAgainInSeconds = 0) => ({
  newEmail: { address: ADDRESS, code, askAgainInSeconds },
})

test("an answer that took so long that the code has arrived meanwhile isn't a failure", async ({
  page,
}) => {
  await page.goto(PAGE)
  await typeAddress(page, ADDRESS, "أضف بريدك الإلكتروني")
  await page.route(EMAIL, async (route) => {
    await show(page, waiting("sent", 50))
    await route.abort()
  })
  await tapPin(page)
  await expect(code(page)).toBeFocused()
  await expect(receipts(page)).toContainText("أرسلنا رمزاً إلى")
})

test("the page asks what became of the code until it knows", async ({
  page,
}) => {
  await page.clock.install()
  await show(page, waiting("onItsWay", 60))
  await page.goto(PAGE)
  await expect(receipts(page)).toContainText("الرمز في الطريق إلى")
  await expect(code(page)).toBeVisible()
  await expect(receipts(page)).toContainText("يمكنك طلب رمز جديد بعد")

  await show(page, waiting("sent", 50))
  await page.clock.runFor(4_000)
  await expect(receipts(page)).toContainText("أرسلنا رمزاً إلى")
  await page.clock.runFor(51_000)
  await expect(button(page, "أرسل رمزاً جديداً")).toBeVisible()
})

test("whoever listens hears that there is no such mailbox", async ({
  page,
}) => {
  await page.clock.install()
  await show(page, waiting("onItsWay", 60))
  await page.goto(PAGE)
  await code(page).focus()

  await show(page, waiting("refused", 50))
  await page.clock.runFor(4_000)

  await expect(
    receipts(page)
      .getByRole("status")
      .filter({ hasText: "لا يوجد صندوق بريد" }),
  ).toBeVisible()
  await expect(main(page)).toBeFocused() // the field is gone
})

for (const state of ["over", "notSent", "refused"])
  test(`after a new code for one that is "${state}", people type it at once`, async ({
    page,
  }) => {
    await show(page, waiting(state))
    await page.route(
      "**/api/v1/notifications/email/new-code",
      async (route) => {
        await show(page, waiting("onItsWay", 60))
        await route.fulfill({ status: 204 })
      },
    )
    await page.goto(PAGE)
    await button(page, "أرسل رمزاً جديداً").press("Enter")
    await expect(code(page)).toBeFocused()
  })

for (const [email, says] of [
  [{ getsReceipts: true, takesMail: true }, true],
  [{ getsReceipts: false, takesMail: true }, false],
  [{ getsReceipts: true, takesMail: false }, false],
] as const)
  test(`the page for a new address names the old one only if receipts go there: ${JSON.stringify(email)}`, async ({
    page,
  }) => {
    await show(page, { email: { address: ADDRESS, ...email } })
    await page.goto(PAGE)
    await button(
      page,
      email.takesMail ? "تغيير العنوان" : "استخدام عنوان آخر",
    ).tap()
    await expect(title(page)).toHaveText("ما بريدك الإلكتروني؟")
    await expect(page.getByText(`نواصل إرسال الإيصالات إلى`)).toBeVisible({
      visible: says,
    })
  })

for (const [state, says, hasField] of [
  ["over", "لم يعد الرمز", false],
  ["notSent", "تعذّر إرسال الرمز", false],
  ["refused", "لا يوجد صندوق بريد", false],
  ["sent", "أرسلنا رمزاً", true],
] as const)
  test(`a code that is "${state}" says so, and what to do`, async ({
    page,
  }) => {
    await show(page, waiting(state))
    await page.goto(PAGE)
    await expect(receipts(page)).toContainText(says)
    await expect(receipts(page)).toContainText(ADDRESS)
    await expect(code(page)).toBeVisible({ visible: hasField })
    await expect(button(page, "أرسل رمزاً جديداً")).toBeVisible()
    await expect(button(page, "إلغاء هذا العنوان")).toBeVisible()
  })

test("an address without a mailbox can be put right where it was typed", async ({
  page,
}) => {
  await show(page, waiting("refused"))
  await page.goto(PAGE)
  await button(page, "استخدام عنوان آخر").tap()
  await expect(page.getByLabel("البريد الإلكتروني")).toHaveValue(ADDRESS)
  await button(page, "إلغاء").press("Enter")
  await expect(receipts(page)).toContainText(ADDRESS)
  await expect(main(page)).toBeFocused()
})

test("another code replaces the last one, and too many are refused with the time to wait", async ({
  page,
}) => {
  await show(page, waiting("sent"))
  const ASK = "**/api/v1/notifications/email/new-code"
  await page.route(ASK, (route) => route.fulfill({ status: 204 }))
  await page.goto(PAGE)
  await button(page, "أرسل رمزاً جديداً").tap()
  await expect(news(page)).toContainText("أرسلنا رمزاً جديداً")
  await expect(code(page)).toBeFocused()

  await page.route(ASK, (route) =>
    refuse(route, 429, "too-many-email-codes", 7200),
  )
  await button(page, "أرسل رمزاً جديداً").tap()
  await expect(receipts(page).getByRole("alert")).toContainText("بعد ساعتين")
})

test("a code that no longer works asks for a new one", async ({ page }) => {
  await show(page, waiting("sent"))
  await page.route("**/api/v1/notifications/email/code/check", (route) =>
    refuse(route, 400, "unusable-code"),
  )
  await page.goto(PAGE)
  await code(page).fill("123456")
  await expect(receipts(page)).toContainText("لم يعد هذا الرمز صالحاً")
  await expect(code(page)).toHaveValue("")
})

test("an address that takes no mail says so, and can be confirmed again", async ({
  page,
}) => {
  await show(page, {
    email: { address: ADDRESS, getsReceipts: true, takesMail: false },
  })
  await page.goto(PAGE)
  await expect(receipts(page)).toContainText("لا يصل البريد إلى هذا العنوان")
  await expect(receiptsSwitch(page)).toBeHidden()

  const sent = page.waitForRequest(EMAIL)
  await page.route(EMAIL, (route) => route.fulfill({ status: 204 }))
  await button(page, "تأكيده من جديد").tap()
  await pinIsWanted(page, ADDRESS)
  await tapPin(page)
  expect((await sent).postDataJSON()).toMatchObject({ address: ADDRESS })
})

test("without a connection every tap says so, and nothing changes", async ({
  context,
  page,
}) => {
  await show(page, {
    email: { address: ADDRESS, getsReceipts: true, takesMail: true },
  })
  await page.goto(PAGE)
  await expect(receiptsSwitch(page)).toBeChecked()
  await context.setOffline(true)
  await receiptsSwitch(page).tap()
  await expect(receipts(page).getByRole("alert")).toContainText(
    "تعذّر الاتصال ببايزو الآن",
  )
  await expect(receiptsSwitch(page)).toBeChecked()
})

test("no email address stays on the phone", async ({ page }) => {
  await page.goto(PAGE)
  const address = newAddress()
  await add(page, address)
  const kept = await page.evaluate(() =>
    JSON.stringify([
      Object.entries(localStorage),
      Object.entries(sessionStorage),
      history.state,
      location.href,
      document.title,
    ]),
  )
  expect(kept).not.toContain(address)
  await page.reload()
  await expect(receipts(page)).toContainText(address) // the server says it
})

for (const look of LOOKS)
  test(`every step is accessible and fits: ${look.language}, ${look.theme}`, async ({
    page,
  }) => {
    await page.setViewportSize({ width: 360, height: 640 })
    await page.emulateMedia({ reducedMotion: "reduce" })
    await page.addInitScript((settings) => {
      localStorage.setItem("payzo.preferences", settings)
    }, JSON.stringify(look))
    const LONG = `${"lama.haddad.".repeat(4)}and.family@a-long-name-of-a-mailbox.example`
    const check = async () => {
      await expectOneSignal(page)
      await expectAccessible(page)
      await expectFits(page)
    }
    const email = { address: LONG, getsReceipts: true, takesMail: true }
    for (const [name, change] of [
      ["a code on its way", { email, ...waiting("onItsWay", 40) }],
      ["a code that is over", waiting("over")],
      ["no mailbox", waiting("refused", 80_000)],
      ["a confirmed address", { email }],
      ["takes no mail", { email: { ...email, takesMail: false } }],
    ] as const)
      await test.step(name, async () => {
        await show(page, change)
        await page.goto(PAGE)
        await page.getByRole("region").last().waitFor()
        await expect(page.getByText("@").first()).toBeVisible()
        await expectFocusInSight(page)
        await check()
      })
    await test.step("typing the address, and approving it", async () => {
      await page.getByRole("region").last().getByRole("button").first().tap()
      await page.getByRole("textbox").or(page.getByRole("group")).waitFor()
      await check()
    })
  })
