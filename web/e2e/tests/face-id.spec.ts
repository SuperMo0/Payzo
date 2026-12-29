import { expect, mergeTests, type Page } from "@playwright/test"
import { PIN, refuse, tapPin } from "../customer.ts"
import {
  addFaceId,
  asksAtOnce,
  closeNextQuestion,
  holdNextQuestion,
  turnFaceIdOn,
} from "../passkeys.ts"
import {
  balanceOf,
  button,
  endsWith,
  payByFace,
  paymentsOf,
  type Person,
  pinIsWanted,
  prepare,
  test as withOther,
  title,
  untilPhoneCanSign,
  upToApproving,
  upToFaceId,
  withBank,
} from "../paying.ts"
import { test as withServer } from "../release-server.ts"

const test = mergeTests(withServer, withOther)

// Somebody pays with Face ID or a fingerprint. Chrome plays the phone, and signs with real keys. The server and the bank are the real
// ones, so what the phone signs is really checked. In Safari's engine there is no Face ID to play with: journeys.spec.ts has the PIN there.

const PAY = "/api/v1/payments"
const ASK = "/api/v1/payments/options"
const alert = (page: Page) => page.getByRole("alert")
const usePin = (page: Page) => button(page, "استخدم رقمك السري")
/** It doesn't say that nothing was paid: another window can have done that, and nobody has looked. */
const FAILED = "لم ينجح ذلك. حاول مرة أخرى، أو استخدم رقمك السري."
const NOT_ARRIVED = "لم تصلنا موافقتك بعد. وافق مرة أخرى. لن تُدفع مرتين."
/** What somebody has when they begin, and after they have paid 1,000 once. */
const [ALL, ONE_LESS] = [25_000_000, 24_900_000]

/** Somebody with a bank account and Face ID, on Home. */
async function withFaceId(page: Page) {
  const phone = await addFaceId(page)
  await withBank(page)
  await turnFaceIdOn(page)
  await page.goto("/")
  return phone
}

/** What the app sends to pay, and how often it asks for something to sign. */
function noteRequests(page: Page) {
  const notes = { asked: 0, paid: [] as Record<string, unknown>[] }
  page.on("request", (request) => {
    if (request.method() !== "POST") return
    const path = new URL(request.url()).pathname
    if (path === ASK) notes.asked++
    if (path === PAY)
      notes.paid.push(request.postDataJSON() as Record<string, unknown>)
  })
  return notes
}

/** Nothing has moved, and everything that they approve is still in sight. */
async function expectSamePayment(page: Page, other: Omit<Person, "page">) {
  await expect(title(page)).toContainText(other.name)
  await expect(page.locator("[data-slot=amount]")).toContainText("1,000")
  await expect(page.getByText("بلا رسوم")).toBeVisible()
  expect(await paymentsOf(page)).toEqual([])
}

async function expectPaidOnce(page: Page) {
  await expect
    .poll(async () => (await paymentsOf(page)).map(({ state }) => state))
    .toEqual(["completed"])
  expect(await balanceOf(page)).toBe(ONE_LESS)
}

test("one tap and a look at the phone pay, with everything that they approve in sight", async ({
  page,
  other,
}) => {
  await withFaceId(page)
  const notes = noteRequests(page)
  await upToFaceId(page, other, "1000")
  await expectSamePayment(page, other)
  // Whoever can't see the page hears all of it before they approve.
  const all = new RegExp(
    `${other.name}.*1,000.*بنك الياسمين التجريبي.*بلا رسوم`,
  )
  const group = page.getByRole("group", { name: "تأكيد الدفعة" })
  await expect(group).toBeFocused()
  await expect(group).toHaveAccessibleDescription(all)
  await page.keyboard.press("Tab")
  await expect(payByFace(page)).toBeFocused()
  // An iPhone lets a page ask only right after a tap. So what the phone has to sign is there before it.
  expect(notes.asked).toBe(1)

  await payByFace(page).tap()

  await endsWith(page, "وصلت!")
  await expect(page.getByRole("main")).toContainText(other.name)
  expect(notes.asked).toBe(1)
  expect(notes.paid.map((request) => Object.keys(request).sort())).toEqual([
    ["intentId", "passkey"],
  ])
  await expectPaidOnce(page)
})

test("whoever closes the phone's question tries again, and the same payment goes on", async ({
  page,
  other,
}) => {
  const phone = await withFaceId(page)
  await upToFaceId(page, other, "1000")
  const [address, notes] = [page.url(), noteRequests(page)]
  await page.evaluate(() =>
    Promise.allSettled(
      document.getAnimations().map(({ finished }) => finished),
    ),
  ) // a new screen comes up a little
  const places = () =>
    Promise.all(
      [title(page), page.locator("[data-slot=amount]"), payByFace(page)].map(
        (part) => part.boundingBox(),
      ),
    )
  const before = await places()

  await closeNextQuestion(page, "get")
  await payByFace(page).tap()
  await expect(alert(page)).toHaveText(FAILED)
  await expectSamePayment(page, other)
  // What went wrong moves nothing that they approve, and no button. After a tap that one takes a moment to spring back.
  await expect.poll(places).toEqual(before)

  // Somebody else's face pays nothing, and is no wrong PIN.
  await phone.seesOwner(false)
  await payByFace(page).tap()
  await expect(payByFace(page)).toBeEnabled() // the phone has answered
  await expect(alert(page)).toHaveText(FAILED)
  await expectSamePayment(page, other)
  expect(notes.paid).toEqual([])
  expect(notes.asked).toBe(0) // nobody has signed anything, so what is there is still good

  await phone.seesOwner(true)
  await payByFace(page).tap()
  await endsWith(page, "وصلت!")
  expect(page.url()).toBe(address)
  await expectPaidOnce(page)
})

test("an iPhone lets a page ask only right after a tap, so nothing comes between the two", async ({
  page,
  other,
}) => {
  await withFaceId(page)
  await upToFaceId(page, other, "1000")

  expect(await asksAtOnce(payByFace(page))).toBe(true)
  await expect(alert(page)).toHaveText(FAILED)
  await usePin(page).tap()
  await pinIsWanted(page)
  expect(await asksAtOnce(payByFace(page))).toBe(true) // the key in the corner
  await expect(alert(page)).toHaveText(FAILED)
})

test("somebody else's key pays nothing, and the PIN still does", async ({
  page,
  other,
}) => {
  const phone = await withFaceId(page)
  await upToFaceId(page, other, "1000")
  await phone.getsForeignKeys()

  const refused = page.waitForResponse(`**${PAY}`)
  await payByFace(page).tap()
  expect(await (await refused).json()).toMatchObject({
    type: "/problems/wrong-passkey",
  })
  await expect(alert(page)).toHaveText(FAILED)
  await expectSamePayment(page, other)

  await usePin(page).tap()
  await tapPin(page)
  await endsWith(page, "وصلت!")
  await expectPaidOnce(page)
})

test("the PIN is one tap away, and one key leads back to Face ID", async ({
  page,
  other,
}) => {
  await withFaceId(page)
  await upToFaceId(page, other, "1000")
  await closeNextQuestion(page, "get")
  await payByFace(page).tap()
  await expect(alert(page)).toHaveText(FAILED)

  await usePin(page).tap()
  await pinIsWanted(page)
  await expect(alert(page)).toHaveCount(0) // that was about Face ID
  await expect(page.getByRole("group")).toBeFocused() // a keyboard types at once
  await expectSamePayment(page, other)
  await tapPin(page, "135790")
  await expect(alert(page)).toHaveText(
    "الرقم السري غير صحيح. بقيت لك 4 محاولات.",
  )

  // The key in the corner asks the phone at once.
  await closeNextQuestion(page, "get")
  await payByFace(page).tap()
  await expect(alert(page)).toHaveText(FAILED)
  await expect(usePin(page)).toBeVisible()

  await usePin(page).tap()
  await tapPin(page)
  await endsWith(page, "وصلت!")
  await expectPaidOnce(page)
})

test("a phone without Face ID shows only the PIN, and no key for anything else", async ({
  page,
  other,
}) => {
  await withBank(page)
  const id = await prepare(page, other.number, 100_000)
  await page.goto(`/pay/approve/${id}`)

  await pinIsWanted(page)
  await expect(payByFace(page)).toHaveCount(0)
  await expect(usePin(page)).toHaveCount(0)
})

test("two windows with the same payment: an old question is asked anew by itself, and it is paid once", async ({
  page,
  other,
}) => {
  const phone = await withFaceId(page)
  await upToFaceId(page, other, "1000")
  // The second one asks too, and what the first one has to sign doesn't count any more.
  const second = await page.context().newPage()
  await addFaceId(second, await phone.keys()) // Chrome gives each page a phone of its own
  await untilPhoneCanSign(second, () => second.goto(page.url()))

  // In each of them, the owner looks at the phone, and it was the old question. Nobody says that it wasn't them.
  for (const window of [page, second]) {
    await window.bringToFront()
    const asksAnew = window.waitForResponse(`**${ASK}`)
    await payByFace(window).tap()
    await expect(alert(window)).toHaveText(FAILED)
    await expect(window.getByText("لم يتأكد بايزو")).toHaveCount(0)
    await asksAnew
    await expect(payByFace(window)).toBeEnabled()
  }
  expect(await paymentsOf(page)).toEqual([])

  await payByFace(second).tap()
  await endsWith(second, /^وصلت!?$/)
  await page.bringToFront()
  await endsWith(page, /^وصلت!?$/)
  await expectPaidOnce(page)
})

test("a question that somebody has used up is asked anew by itself too", async ({
  page,
  other,
}) => {
  await withFaceId(page)
  await upToFaceId(page, other, "1000")
  const intentId = page.url().split("/").at(-1)!
  const used = await page.request.post(PAY, {
    headers: { "Idempotency-Key": `"${crypto.randomUUID()}"` },
    data: { intentId, passkey: {} },
  })
  expect(await used.json()).toMatchObject({ type: "/problems/wrong-passkey" })

  const asksAnew = page.waitForResponse(`**${ASK}`)
  const refused = page.waitForResponse(`**${PAY}`)
  await payByFace(page).tap()
  expect(await (await refused).json()).toMatchObject({
    type: "/problems/challenge-over",
  })
  await expect(alert(page)).toHaveText(FAILED)
  await asksAnew

  await payByFace(page).tap()
  await endsWith(page, "وصلت!")
  await expectPaidOnce(page)
})

test("a tap before the question has come waits for it, and after a lost one it is asked again", async ({
  page,
  server,
  other,
}) => {
  await withFaceId(page)
  await page.goto(server.url)
  server.holdNext(ASK)
  await upToApproving(page, other, "1000")
  await expect.poll(() => server.holding).toBe(1)

  await payByFace(page).tap()
  await expect(payByFace(page)).toHaveAttribute("aria-busy", "true")
  await payByFace(page).tap({ force: true }) // whoever is impatient asks only once
  server.breakOff()
  await expect(alert(page)).toHaveText(/^تعذّر الاتصال ببايزو الآن\./)
  await expectSamePayment(page, other)

  await payByFace(page).tap()
  await endsWith(page, "وصلت!")
  expect(server.asked.filter((path) => path === ASK)).toHaveLength(2)
  await expectPaidOnce(page)
})

test("an approval that never got through is asked for again, and Face ID gives it", async ({
  page,
  server,
  other,
}) => {
  await withFaceId(page)
  await page.goto(server.url)
  await upToFaceId(page, other, "1000")
  server.holdNext(PAY)

  await payByFace(page).tap()
  await expect.poll(() => server.holding).toBe(1)
  // While the bank is asked, there is nothing left to tap.
  await expect(page.getByText("نسأل البنك…").first()).toBeVisible()
  await expect(payByFace(page)).toBeHidden()
  await expect(usePin(page)).toBeHidden()
  await expect(page.getByRole("link", { name: "رجوع" })).toHaveCount(0)
  server.reachable = false
  server.breakOff()
  await expect(page.getByText("لا نعرف إن أُرسلت الدفعة.")).toBeVisible()

  server.reachable = true
  await expect(alert(page)).toHaveText(NOT_ARRIVED, { timeout: 20_000 })

  // It can still arrive late. So the page goes on saying that, also if they close the phone's question, or if it was an old one.
  await closeNextQuestion(page, "get")
  await payByFace(page).tap()
  await expect(payByFace(page)).not.toHaveAttribute("aria-busy", "true")
  await expect(alert(page)).toHaveText(NOT_ARRIVED)
  const intentId = page.url().split("/").at(-1)!
  await page.request.post(ASK, { data: { intentId } })
  const refused = page.waitForResponse(`**${PAY}`)
  const asksAnew = page.waitForResponse(`**${ASK}`)
  await payByFace(page).tap()
  expect(await (await refused).json()).toMatchObject({
    type: "/problems/wrong-passkey",
  })
  await asksAnew
  await expect(alert(page)).toHaveText(NOT_ARRIVED)

  await payByFace(page).tap()
  await endsWith(page, "وصلت!")
  await expectPaidOnce(page)
})

test("when only the answer gets lost, the page finds out that it was paid", async ({
  page,
  server,
  other,
}) => {
  await withFaceId(page)
  await page.goto(server.url)
  await upToFaceId(page, other, "1000")
  server.losesAnswerOf = PAY

  await payByFace(page).tap()

  await expect(title(page)).toHaveText("وصلت", { timeout: 20_000 })
  await expect(payByFace(page)).toBeHidden()
  expect(server.asked.filter((path) => path === PAY)).toHaveLength(1)
  await expectPaidOnce(page)
})

for (const [who, go] of [
  [
    "leaves",
    async (page: Page) => {
      await page.getByRole("link", { name: "رجوع" }).tap()
      await expect(button(page, "متابعة")).toBeVisible()
    },
  ],
  [
    "takes the PIN",
    async (page: Page) => {
      await usePin(page).tap()
      await pinIsWanted(page)
    },
  ],
] as const)
  test(`whoever ${who} while the phone still asks closes its question, and pays nothing`, async ({
    page,
    other,
  }) => {
    const phone = await withFaceId(page)
    const notes = noteRequests(page)
    const signed = async () => (await phone.keys())[0]!.signCount
    const before = await signed()
    await upToFaceId(page, other, "1000")
    const ownerLooks = await holdNextQuestion(page)
    await payByFace(page).tap()
    await expect(payByFace(page)).toHaveAttribute("aria-busy", "true")

    await go(page)
    expect(await ownerLooks()).toBe("AbortError")

    expect(await signed()).toBe(before)
    expect(notes.paid).toEqual([])
    expect(await balanceOf(page)).toBe(ALL)
  })

test("whoever takes longer than two minutes is back at the amount, and doesn't look at the phone in vain", async ({
  page,
  other,
}) => {
  await withFaceId(page)
  await page.clock.install()
  await page.goto("/")
  const notes = noteRequests(page)
  await upToFaceId(page, other, "1000")
  await page.evaluate(() => {
    navigator.credentials.get = () => {
      throw new Error("The phone was asked.")
    }
  })
  // Nobody can move the server's clock from here.
  await page.route(`**${ASK}`, (route) => refuse(route, 409, "intent-over"))
  await page.clock.fastForward("02:01")

  await payByFace(page).tap()

  await expect(page.getByText("مرّت أكثر من دقيقتين.")).toBeVisible()
  await expect(button(page, "متابعة")).toBeVisible()
  expect(notes.paid).toEqual([])
})

test("where Face ID was turned off meanwhile, the page says so and takes the PIN", async ({
  page,
  other,
}) => {
  await withFaceId(page)
  const id = await prepare(page, other.number, 100_000)
  const approved = await page.request.post("/api/v1/approvals", {
    data: { for: "removePasskey", pin: PIN },
  })
  const { approval } = (await approved.json()) as { approval: string }
  await untilPhoneCanSign(page, () => page.goto(`/pay/approve/${id}`))
  const off = await page.request.delete("/api/v1/me/passkey", {
    headers: { "Payzo-Approval": approval },
  })
  expect(off.status()).toBe(204)

  await payByFace(page).tap()

  // What the phone signed is worth nothing, and the page asks anew. That says why.
  await pinIsWanted(page)
  await expect(alert(page)).toHaveText(
    "بصمة الوجه أو الإصبع غير مفعّلة لبايزو على هذا الهاتف. استخدم رقمك السري.",
  )
  await tapPin(page)
  await endsWith(page, "وصلت!")
  await expectPaidOnce(page)
})

test("on a phone that has used up its PINs, Face ID still pays and the PIN says why it doesn't", async ({
  page,
  other,
}) => {
  await withFaceId(page)
  const first = await prepare(page, other.number, 100_000)
  await page.goto(`/pay/approve/${first}`)
  await usePin(page).tap()
  for (const left of ["4 محاولات", "3 محاولات", "محاولتان", "محاولة واحدة"]) {
    await tapPin(page, "135790")
    await expect(alert(page)).toHaveText(
      `الرقم السري غير صحيح. بقيت لك ${left}.`,
    )
  }
  await tapPin(page, "135790")
  await expect(title(page)).toHaveText("أوقفنا الدفع")

  // Face ID also chooses the new PIN that opens payments again.
  await page.getByRole("link", { name: "اختر رقماً سرياً جديداً" }).tap()
  await button(page, "استخدم بصمة الوجه أو الإصبع").tap()
  await expect(title(page)).toHaveText("اختر رقماً سرياً جديداً")
  await tapPin(page, "730264")
  await expect(title(page)).toHaveText("أعد كتابة الرقم السري")
  await tapPin(page, "730264")
  await expect(title(page)).toHaveText("تغيّر رقمك السري")

  await page.goto("/")
  await upToFaceId(page, other, "1000")
  await usePin(page).tap()
  await tapPin(page, "730264")
  await expect(alert(page)).toHaveText(
    /سجّل خروجك.*ما زال بإمكانك استخدام بصمة الوجه أو الإصبع\.$/,
  )
  await payByFace(page).tap()
  await endsWith(page, "وصلت!")
  await expectPaidOnce(page)
})
