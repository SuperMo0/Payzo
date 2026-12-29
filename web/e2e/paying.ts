import { execFileSync } from "node:child_process"
import { randomUUID } from "node:crypto"
import {
  type Browser,
  devices,
  expect,
  type Page,
  test as base,
} from "@playwright/test"
import { linkOnScreen, newNumber, PIN, signUp } from "./customer.ts"
import { root } from "./stack.ts"
import { accountsAtBank, tellBank, type Wish } from "./test-bank.ts"

export const JASMINE = "بنك الياسمين التجريبي"
export const CLOUD = "بنك الغيمة التجريبي"

/** Somebody with an account at a test bank, on a phone of their own. */
export type Person = { page: Page; number: string; name: string }

type Account = { id: string; bank: string; name: string; ending: string }

type Payment = {
  id: string
  state: string
  amount: number
  person: string
  note: string | null
}

async function read<T>(page: Page, path: string) {
  const answer = await page.request.get(`/api/v1${path}`)
  await expect(answer, path).toBeOK()
  return (await answer.json()) as T
}

export const accountsOf = (page: Page) =>
  read<Account[]>(page, "/linked-accounts")

export const paymentsOf = async (page: Page) =>
  (await read<{ payments: Payment[] }>(page, "/payments")).payments

/** What is in somebody's first account, in hundredths of a lira. The bank says it. */
export async function balanceOf(page: Page) {
  const [first] = await accountsOf(page)
  const path = `/linked-accounts/${first!.id}/balance`
  return (await read<{ amount: number }>(page, path)).amount
}

/** Signs up, links an account at each of these banks, and stays on Home. */
export async function withBank(
  page: Page,
  banks = [JASMINE],
  address = "/",
): Promise<Person> {
  const number = await signUp(page, newNumber())
  await page.goto(address)
  for (const bank of banks) await linkOnScreen(page, bank)
  return { page, number, name: (await accountsOf(page))[0]!.name }
}

/** The same on another phone. */
export const somebodyElse = async (browser: Browser, banks = [JASMINE]) =>
  withBank(await browser.newPage(), banks)

/**
 * Tests with `other`, who gets money. Linking a bank takes seconds, so it's one person for many tests. Never look at their
 * balance: other tests pay them too. If the recipient's side matters, take `somebodyElse`.
 */
export const test = base.extend<object, { other: Omit<Person, "page"> }>({
  other: [
    async ({ browser }, use) => {
      const context = await browser.newContext({
        ...devices["Pixel 7"],
        baseURL: process.env.PAYZO_URL,
      })
      const { number, name } = await withBank(await context.newPage())
      await context.close()
      await use({ number, name })
    },
    { scope: "worker" },
  ],
})

/** Prepares a payment without the screens, and returns its id. */
export async function prepare(
  page: Page,
  phone: string,
  amount: number,
  note: string | null = null,
) {
  const [from] = await accountsOf(page)
  const answer = await page.request.post("/api/v1/payment-intents", {
    headers: { "Idempotency-Key": `"${randomUUID()}"` },
    data: { fromAccountId: from!.id, phone, samePersonAs: null, amount, note },
  })
  await expect(answer).toBeOK()
  return ((await answer.json()) as { id: string }).id
}

/** Pays without the screens, and waits until it has arrived. */
export async function payQuietly(
  page: Page,
  phone: string,
  amount: number,
  note: string | null = null,
) {
  const intentId = await prepare(page, phone, amount, note)
  const answer = await page.request.post("/api/v1/payments", {
    headers: { "Idempotency-Key": `"${intentId}"` },
    data: { intentId, pin: PIN },
  })
  await expect(answer).toBeOK()
  const { id } = (await answer.json()) as Payment
  await expect
    .poll(async () => (await read<Payment>(page, `/payments/${id}`)).state)
    .toBe("completed")
  return id
}

export const button = (page: Page, name: string) =>
  page.getByRole("button", { name, exact: true })

export const title = (page: Page) => page.getByRole("heading", { level: 1 })

/** Types on the keys of the screen: a phone number, or an amount such as "1250.5". */
export async function tapKeys(page: Page, keys: string) {
  for (const key of keys)
    await button(page, key === "." ? "فاصلة عشرية" : key).tap()
}

/** From Home to the amount for this person, on the way that people take. */
export async function choosePerson(
  page: Page,
  { number, name }: Omit<Person, "page">,
) {
  await page.getByRole("link", { name: "إرسال", exact: true }).tap()
  await page.getByRole("link", { name: "رقم الهاتف" }).tap()
  await expect(button(page, "لصق")).toBeVisible()
  await tapKeys(page, `0${number}`)
  await expect(page.getByRole("status").getByText(name)).toBeVisible()
  await button(page, "متابعة").tap()
  await expect(button(page, "فاصلة عشرية")).toBeVisible()
}

/** From Home to the PIN that approves it. */
export async function upToPin(
  page: Page,
  to: Omit<Person, "page">,
  amount: string,
) {
  await upToApproving(page, to, amount)
  await pinIsWanted(page)
}

/** The button for Face ID on the page that approves a payment, and what its key on the pad of the PIN is called. */
export const payByFace = (page: Page) =>
  button(page, "ادفع ببصمة الوجه أو الإصبع")

/** Goes to that button in some way, and waits until the page also has what the phone has to sign. */
export async function untilPhoneCanSign(
  page: Page,
  go: () => Promise<unknown>,
) {
  const question = page.waitForResponse("**/api/v1/payments/options")
  await go()
  await expect(payByFace(page)).toBeVisible()
  await (await question).finished()
}

/** From Home to the amount, and one tap further to the page that approves it. */
export async function upToApproving(
  page: Page,
  to: Omit<Person, "page">,
  amount: string,
) {
  await choosePerson(page, to)
  await tapKeys(page, amount)
  await button(page, "متابعة").tap()
}

/** From Home to the button that asks the phone, for somebody who has Face ID on. */
export const upToFaceId = (
  page: Page,
  ...payment: [to: Omit<Person, "page">, amount: string]
) => untilPhoneCanSign(page, () => upToApproving(page, ...payment))

/** The page that takes the PIN is there. The one before it has keys with the same digits. */
export const pinIsWanted = (page: Page) =>
  expect(page.getByRole("group", { name: "اكتب رقمك السري" })).toBeVisible()

/** The page after a payment. First the bank has to answer, and while many tests run, that can take a few seconds. */
export const endsWith = (
  page: Page,
  words: string | RegExp,
  timeout = 20_000,
) => expect(title(page)).toHaveText(words, { timeout })

/** Asks the database of the test bank, which Payzo itself never can. */
const atTheBank = (sql: string) =>
  execFileSync("docker", [...PSQL, "-c", sql], {
    cwd: root,
    encoding: "utf8",
  }).trim()

const PSQL =
  "compose exec -T postgres psql -U postgres -At test_bank_core".split(" ")

/** The first account that somebody opened, as the bank has it. */
const accountOf = ({ number }: Pick<Person, "number">) =>
  accountsAtBank(`+963${number}`)[0]!

/** How the bank behaves from now on with the payments of this person's first account. Nobody else notices. */
export const tellBankOf = (person: Pick<Person, "number">, wish: Wish) => {
  tellBank(accountOf(person), wish)
}

/** Moves money between somebody's account and the bank's own one for test money, in lira. */
function book(
  person: Person,
  { from, to }: { from?: "bank"; to?: "bank" },
  lira: number,
  isFromGateway: boolean,
) {
  const { bank, number: account } = accountOf(person)
  const nameOf = (side?: "bank") => (side ? "TEST-MONEY" : account)
  atTheBank(
    `insert into core.bookings (id, arrival_id, bank, to_bank, partner, reference, from_account, to_account, amount, is_from_gateway, booked_at)
      values (gen_random_uuid(), gen_random_uuid(), '${bank}', '${bank}', 'another-app', 'TEST-${randomUUID().slice(0, 13)}', '${nameOf(from)}', '${nameOf(to)}', ${lira}, ${isFromGateway}, now())`,
  )
}

export const giveMoney = (person: Person, lira: number) => {
  book(person, { from: "bank" }, lira, false)
}

/**
 * As if they had spent it.
 * @param byAnotherApp Over the same connection as Payzo's. That counts for what the bank lets it move in a day.
 */
export const takeMoney = (
  person: Person,
  lira: number,
  { byAnotherApp = false } = {},
) => {
  book(person, { to: "bank" }, lira, byAnotherApp)
}
