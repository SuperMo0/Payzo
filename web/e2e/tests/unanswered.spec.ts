import { expect, mergeTests, type Page } from "@playwright/test"
import {
  linkOnScreen,
  lockOnServer,
  noArrivals,
  refuse,
  signUp,
  tapPin,
} from "../customer.ts"
import {
  balanceOf,
  button,
  endsWith,
  paymentsOf,
  pinIsWanted,
  test as withOther,
  title,
  upToPin,
} from "../paying.ts"
import { idOf, intentOf, STATES, withPayments } from "../payments.ts"
import { type ReleaseServer, test as withServer } from "../release-server.ts"

const test = mergeTests(withServer, withOther)

// Somebody has approved a payment, and something goes wrong before the answer is there. Whatever it is, the screen says no more
// than anybody knows, and nobody pays twice. The bank and the server are the real ones: only the way there breaks.

const PAY = "/api/v1/payments"
const NOT_ARRIVED =
  "لم تصلنا موافقتك بعد. اكتب رقمك السري مرة أخرى. لن تُدفع مرتين."
const nobodyKnows = (page: Page) => page.getByText("لا نعرف إن أُرسلت الدفعة.")
type Other = Parameters<typeof upToPin>[1]
const pad = (page: Page) => page.getByText("اكتب رقمك السري")

/** Watches from now on, and says whether at any moment there was a pad that takes digits. */
async function notePad(page: Page) {
  const notes = await page.evaluateHandle(() => {
    const notes = { tookDigits: false }
    const look = () => {
      const key = document.querySelector("main [role=group] [dir=ltr] button")
      if (key?.ariaDisabled === "false") notes.tookDigits = true
    }
    look()
    new MutationObserver(look).observe(document, {
      attributes: true,
      childList: true,
      subtree: true,
    })
    return notes
  })
  return () => notes.evaluate(({ tookDigits }) => tookDigits)
}

/** Somebody is about to pay 1,000 through a connection that can break. */
async function aboutToPay(page: Page, server: ReleaseServer, other: Other) {
  await page.goto("/")
  await linkOnScreen(page)
  await page.goto(server.url)
  await upToPin(page, other, "1000")
}

async function expectPaidOnce(page: Page) {
  await expect
    .poll(async () => (await paymentsOf(page)).map(({ state }) => state))
    .toEqual(["completed"])
  expect(await balanceOf(page)).toBe(24_900_000)
}

test("an approval that never got through is asked for again, and says that this pays only once", async ({
  page,
  server,
  other,
}) => {
  await aboutToPay(page, server, other)
  const intent = page.url().split("/").at(-1)!
  const keys: (string | undefined)[] = []
  page.on("request", (request) => {
    if (request.method() === "POST" && request.url().endsWith(PAY))
      keys.push(request.headers()["idempotency-key"])
  })
  server.holdNext(PAY)

  await tapPin(page)
  await expect.poll(() => server.holding).toBe(1)
  await expect(page.getByText("نسأل البنك…").first()).toBeVisible()
  await expect(nobodyKnows(page)).toBeHidden()
  server.reachable = false
  server.breakOff()

  await expect(title(page)).toHaveText("انقطع الاتصال")
  await expect(nobodyKnows(page)).toBeVisible()
  await expect(page.getByText("لا تدفع مرة أخرى.")).toBeVisible()
  await expect(page.getByText("1,000").first()).toBeVisible()

  server.reachable = true
  await expect(page.getByRole("alert")).toHaveText(NOT_ARRIVED, {
    timeout: 20_000,
  })
  await expect(title(page)).toContainText(other.name)
  expect(await paymentsOf(page)).toEqual([])

  await tapPin(page)
  await endsWith(page, "وصلت!")
  // The same request again, and also after a reload: its key is what stands in the address.
  expect(keys).toEqual([`"${intent}"`, `"${intent}"`])
  await expectPaidOnce(page)
})

test("when only the answer gets lost, the page finds out that it was paid, and asks for no PIN again", async ({
  page,
  server,
  other,
}) => {
  await aboutToPay(page, server, other)
  server.losesAnswerOf = PAY

  await tapPin(page)

  await expect(title(page)).toHaveText("وصلت", { timeout: 20_000 })
  await expect(pad(page)).toBeHidden()
  expect(server.asked.filter((path) => path === PAY)).toHaveLength(1)
  await expectPaidOnce(page)
})

test("an error of ours after the tap isn't taken for a refusal", async ({
  page,
  server,
  other,
}) => {
  await aboutToPay(page, server, other)
  // The payment is there, and then the server falls over.
  await page.route(`**${PAY}`, async (route) => {
    await route.fetch()
    await refuse(route, 503, "try-later") // a name makes it no refusal
  })
  let answer = () => {}
  const wait = new Promise<void>((resolve) => (answer = resolve))
  await page.route("**/api/v1/payment-intents/*", async (route) => {
    await wait
    await route.continue()
  })

  await tapPin(page)

  await expect(title(page)).toHaveText("لم يصلنا جواب بعد")
  await expect(nobodyKnows(page)).toBeVisible()
  await expect(pad(page)).toBeHidden()
  answer()
  await expect(title(page)).toHaveText("وصلت", { timeout: 20_000 })
  await expectPaidOnce(page)
})

test("whoever opens the app again in the middle reads what became of it", async ({
  page,
  server,
  other,
}) => {
  await aboutToPay(page, server, other)
  const address = page.url()

  // Before anything was approved, a reload changes nothing.
  await page.reload()
  await expect(title(page)).toContainText(other.name)
  await expect(page.getByText("1,000 ل.س")).toBeVisible()

  await page.waitForFunction(() => navigator.serviceWorker.controller !== null)
  server.losesAnswerOf = PAY
  await tapPin(page)
  await expect.poll(() => server.asked.includes(PAY)).toBe(true)
  await page.close()

  // First without a connection: the phone has kept the page, and nobody knows what became of the payment.
  server.reachable = false
  const again = await page.context().newPage()
  await again.goto(address)
  await expect(title(again)).toHaveText("لا نعرف إن أُرسلت الدفعة")
  await expect(again.getByRole("alert")).toContainText("لا تدفع مرة أخرى")
  await expect(pad(again)).toBeHidden()
  server.reachable = true
  await endsWith(again, /^وصلت!?$/)
  await expect(pad(again)).toBeHidden()
  await expectPaidOnce(again)
})

test("two windows with the same payment, and a PIN in each, pay once", async ({
  page,
  server,
  other,
}) => {
  await aboutToPay(page, server, other)
  const second = await page.context().newPage()
  await second.goto(page.url())
  await expect(title(second)).toContainText(other.name)
  await tapPin(second, "48151")
  await page.bringToFront()
  await tapPin(page, "48151")

  await Promise.all([
    button(page, "6").tap(),
    button(second, "6").dispatchEvent("click"),
  ])

  await endsWith(page, /^وصلت!?$/)
  await second.bringToFront()
  await endsWith(second, /^وصلت!?$/)
  await expectPaidOnce(page)
})

test("while nobody knows what became of it, the way back leads to the answer and not to the amount", async ({
  page,
  server,
  other,
}) => {
  await aboutToPay(page, server, other)
  const backWhileAsking = async (pin?: string) => {
    server.holdNext(PAY)
    await tapPin(page, pin)
    await expect.poll(() => server.holding).toBe(1)
    await page.goBack()
    await expect(page).toHaveURL(/\/pay\/approve\//)
    await expect(button(page, "متابعة")).toBeHidden()
  }

  // What the server says finds whoever has been away meanwhile: that nothing was sent, and why.
  await backWhileAsking("135790")
  server.letGo()
  await expect(page.getByRole("alert")).toHaveText(
    "الرقم السري غير صحيح. بقيت لك 4 محاولات.",
  )

  await backWhileAsking()
  const tookDigits = await notePad(page)
  server.letGo()
  await endsWith(page, /^وصلت!?$/)
  // Not for a moment: whoever types a PIN again believes that they pay again.
  expect(await tookDigits()).toBe(false)
  await expectPaidOnce(page)
})

test("whoever unlocks another tab while their approval is on its way finds it as it was", async ({
  page,
  context,
  server,
  other,
}) => {
  const number = await signUp(page)
  await aboutToPay(page, server, other)
  const second = await context.newPage()
  await second.goto(`${server.url}/me`)
  await expect(title(second)).toHaveText("ملفي")
  await page.bringToFront()
  server.holdNext(PAY)
  await tapPin(page)
  await expect.poll(() => server.holding).toBe(1)
  // If this tab asks something while the server has locked the phone, it is locked too. That is another test's story.
  await noArrivals(page)
  let unlock = () => {}
  const isUnlocked = new Promise<void>((resolve) => (unlock = resolve))
  await page.route("**/payment-intents/*", async (route) => {
    await isUnlocked
    await route.continue()
  })
  const tookDigits = await notePad(page)

  lockOnServer(number)
  await second.bringToFront()
  await second.reload()
  await second.getByText("لفتح بايزو").waitFor()
  await tapPin(second)
  await expect(title(second)).toHaveText("ملفي")
  unlock()
  await page.bringToFront()

  await expect(page.getByText("نسأل البنك…").first()).toBeVisible()
  server.letGo()
  await endsWith(page, /^وصلت!?$/)
  expect(await tookDigits()).toBe(false)
  await expectPaidOnce(page)
})

test("a payment that turns up after no answer came stays on its page until the bank has said something", async ({
  page,
}) => {
  const id = "01938f00-0000-7000-8000-00000000000a"
  let intent = intentOf({ id })
  await page.route("**/payment-intents/*", (route) =>
    route.fulfill({ json: intent }),
  )
  await page.route(`**${PAY}`, (route) => refuse(route, 500, "x"))
  await withPayments(page, STATES.sending!)
  await page.goto(`/pay/approve/${id}`)
  await pinIsWanted(page)
  intent = intentOf({ id, paymentId: idOf(0) })

  await tapPin(page)
  await expect(title(page)).toHaveText("لم يصلنا جواب بعد")
  const tookDigits = await notePad(page)

  await expect(title(page)).toHaveText("نرسلها الآن")
  await expect(page.getByText("لا تدفع مرة أخرى.")).toBeVisible()
  expect(await tookDigits()).toBe(false)
  await expect(pad(page)).toBeHidden()
})

test("payments that are locked while nobody knows what became of one don't claim that nothing was sent", async ({
  page,
  server,
  other,
}) => {
  await aboutToPay(page, server, other)
  await page.route("**/api/v1/me", async (route) => {
    const answer = await route.fetch()
    const me = (await answer.json()) as object
    await route.fulfill({ json: { ...me, paymentLock: "newPin" } })
  })
  await page.route("**/payment-intents/*", (route) => route.abort())
  server.losesAnswerOf = PAY
  await tapPin(page)
  await expect(nobodyKnows(page)).toBeVisible()
  // The app hears of the lock when somebody comes back to it.
  const isLocked = page.waitForResponse("**/api/v1/me")
  await page.evaluate(() =>
    document.dispatchEvent(new Event("visibilitychange", { bubbles: true })),
  )
  await isLocked

  await page.goBack()

  await expect(page).toHaveURL(/\/pay\/approve\//)
  await expect(nobodyKnows(page)).toBeVisible()
  await expect(page.getByRole("main")).not.toContainText("لم يُرسل شيء")
  await page.unroute("**/payment-intents/*")
  await endsWith(page, /^وصلت!?$/)

  // Everywhere else it speaks only of the wrong PINs. Money can have left the account before them.
  await page.goto(`${server.url}/pay`)
  await expect(title(page)).toHaveText("أوقفنا الدفع")
  await expect(page.getByRole("main")).toContainText(
    "لم يُرسل شيء بهذه المحاولات.",
  )
  await expect(page.getByRole("main")).not.toContainText("مالك في حسابك")
})

test("an amount whose answer got lost is prepared once, and goes on where it was", async ({
  page,
  server,
  other,
}) => {
  await page.goto("/")
  await linkOnScreen(page)
  await page.goto(server.url)
  const keys: (string | undefined)[] = []
  const intents: string[] = []
  page.on("request", (request) => {
    if (request.url().endsWith("/payment-intents"))
      keys.push(request.headers()["idempotency-key"])
  })
  page.on("response", async (response) => {
    if (response.url().endsWith("/payment-intents"))
      intents.push(((await response.json()) as { id: string }).id)
  })
  server.losesAnswerOf = "/api/v1/payment-intents"
  await page.getByRole("link", { name: "إرسال", exact: true }).tap()
  await page.getByRole("link", { name: "رقم الهاتف" }).tap()
  await page
    .getByRole("textbox", { name: "رقم الهاتف" })
    .fill(`0${other.number}`)
  await button(page, "متابعة").tap()
  await button(page, "7").tap()

  await button(page, "متابعة").tap()
  await expect(page.getByRole("alert")).toContainText("تعذّر الاتصال ببايزو")
  await button(page, "متابعة").tap()

  await expect(pad(page)).toBeVisible()
  expect(keys).toHaveLength(2)
  expect(keys[0]).toMatch(/^"[\w-]{36}"$/)
  expect(keys[1]).toBe(keys[0])
  expect(page.url()).toContain(intents[0])
})

test("without a connection nothing can be sent, and Home doesn't pretend it could", async ({
  page,
  server,
}) => {
  await page.goto("/")
  await linkOnScreen(page)
  await page.goto(server.url)
  const send = page.getByRole("link", { name: "إرسال", exact: true })
  await expect(send).toBeVisible()

  server.reachable = false
  await page.context().setOffline(true)

  await expect(send).toBeHidden()
  await expect(button(page, "إرسال")).toBeDisabled()

  server.reachable = true
  await page.context().setOffline(false)
  await expect(send).toBeVisible()
})
