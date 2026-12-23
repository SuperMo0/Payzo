import { expect, type Page } from "@playwright/test"
import { refuse, tapPin } from "../customer.ts"
import {
  balanceOf,
  button,
  type Person,
  paymentsOf,
  somebodyElse,
  title,
  upToPin,
  withBank,
} from "../paying.ts"
import { type ReleaseServer, test } from "../release-server.ts"

// Somebody has approved a payment, and something goes wrong before the answer is there. Whatever it is, the screen says no more
// than anybody knows, and nobody pays twice. The bank and the server are the real ones: only the way there breaks.

const PAY = "/api/v1/payments"
const NOT_ARRIVED =
  "لم تصلنا موافقتك بعد. اكتب رقمك السري مرة أخرى. لن تُدفع مرتين."
const nobodyKnows = (page: Page) => page.getByText("لا نعرف إن أُرسلت الدفعة.")
const pad = (page: Page) => page.getByText("اكتب رقمك السري")

/** Two people with a bank, and one of them is about to pay 1,000 to the other through a connection that can break. */
async function aboutToPay(page: Page, server: ReleaseServer) {
  const other = await somebodyElse(page.context().browser()!)
  await withBank(page)
  await page.goto(server.url)
  await upToPin(page, other, "1000")
  return other
}

async function expectPaidOnce(page: Page, other: Person) {
  await expect
    .poll(async () => (await paymentsOf(page)).map(({ state }) => state))
    .toEqual(["completed"])
  expect(await balanceOf(page)).toBe(24_900_000)
  expect(await balanceOf(other.page)).toBe(25_100_000)
}

test("an approval that never got through is asked for again, and says that this pays only once", async ({
  page,
  server,
}) => {
  const other = await aboutToPay(page, server)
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
  await expect(title(page)).toHaveText("وصلت!")
  // The same request again, and also after a reload: its key is what stands in the address.
  expect(keys).toEqual([`"${intent}"`, `"${intent}"`])
  await expectPaidOnce(page, other)
})

test("when only the answer gets lost, the page finds out that it was paid, and asks for no PIN again", async ({
  page,
  server,
}) => {
  const other = await aboutToPay(page, server)
  server.losesAnswerOf = PAY

  await tapPin(page)

  await expect(title(page)).toHaveText("وصلت", { timeout: 20_000 })
  await expect(pad(page)).toBeHidden()
  expect(server.asked.filter((path) => path === PAY)).toHaveLength(1)
  await expectPaidOnce(page, other)
})

test("an error of ours after the tap isn't taken for a refusal", async ({
  page,
  server,
}) => {
  const other = await aboutToPay(page, server)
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
  await expectPaidOnce(page, other)
})

test("whoever opens the app again in the middle reads what became of it", async ({
  page,
  server,
}) => {
  const other = await aboutToPay(page, server)
  const address = page.url()

  // Before anything was approved, a reload changes nothing.
  await page.reload()
  await expect(title(page)).toContainText(other.name)
  await expect(page.getByText("1,000 ل.س")).toBeVisible()

  server.losesAnswerOf = PAY
  await tapPin(page)
  await expect.poll(() => server.asked.includes(PAY)).toBe(true)
  await page.close()

  const again = await page.context().newPage()
  await again.goto(address)
  await expect(title(again)).toHaveText(/^وصلت!?$/)
  await expect(pad(again)).toBeHidden()
  await expectPaidOnce(again, other)
})

test("two windows with the same payment, and a PIN in each, pay once", async ({
  page,
  server,
}) => {
  const other = await aboutToPay(page, server)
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

  await expect(title(page)).toHaveText(/^وصلت!?$/, { timeout: 20_000 })
  await second.bringToFront()
  await expect(title(second)).toHaveText(/^وصلت!?$/, { timeout: 20_000 })
  await expectPaidOnce(page, other)
})

test("while nobody knows what became of it, the way back leads to the answer and not to the amount", async ({
  page,
  server,
}) => {
  const other = await aboutToPay(page, server)
  server.holdNext(PAY)
  await tapPin(page)
  await expect.poll(() => server.holding).toBe(1)

  await page.goBack()

  await expect(page).toHaveURL(/\/pay\/approve\//)
  await expect(button(page, "متابعة")).toBeHidden()
  server.letGo()
  await expect(title(page)).toHaveText(/^وصلت!?$/, { timeout: 20_000 })
  await expectPaidOnce(page, other)
})

test("an amount whose answer got lost is prepared once, and goes on where it was", async ({
  page,
  server,
}) => {
  const other = await somebodyElse(page.context().browser()!)
  await withBank(page)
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
  await withBank(page)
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
