import { createHmac, hkdfSync, randomInt } from "node:crypto"
import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import {
  type APIRequestContext,
  expect,
  type Page,
  type Route,
  test as base,
} from "@playwright/test"
import { solveChallenge } from "altcha-lib"
import { deriveKey } from "altcha-lib/algorithms/pbkdf2"
import type { Challenge } from "altcha-lib/types"
import { compose, root } from "./stack.ts"

/** What the first screen says, to everybody who isn't signed in. */
export const FIRST_SCREEN = "من يدك إلى يدهم."

/** Goes from the first screen to the first step of the sign-in. */
export const start = (page: Page) =>
  page.getByRole("link", { name: "ابدأ برقم هاتفك" }).tap()

/** The PIN of every customer here. */
export const PIN = "481516"

/**
 * A Syrian mobile number that no other test has: nine digits after 0 or +963. The PIN is never a part of it, because
 * the server refuses such a PIN as too easy to guess.
 */
export function newNumber(): string {
  const number = `9${randomInt(3, 5)}${String(randomInt(10_000_000)).padStart(7, "0")}`
  return number.includes(PIN) ? newNumber() : number
}

/** The last code that was sent to a number, or the first. For now, codes go to the developer's inbox. */
export async function codeFor(
  request: APIRequestContext,
  number: string,
  { first = false } = {},
) {
  const answer = await request.get("/api/v1/developer/inbox")
  const inbox = (await answer.json()) as { phone: string; code: string }[]
  const sent = inbox.filter(({ phone }) => phone === `+963${number}`)
  return sent.at(first ? -1 : 0)!.code
}

/** Any other code. */
export const wrongCode = (code: string) =>
  code.replace(/.$/, (digit) => String((Number(digit) + 1) % 10))

/** Does a step of the sign-in without its screen. */
async function send(page: Page, path: string, data: unknown) {
  const answer = await page.request.post(`/api/v1${path}`, { data })
  await expect(answer, path).toBeOK()
}

/** Solves the sum that the app solves while somebody types their number. */
export async function solveBotCheck(request: APIRequestContext) {
  const answer = await request.get("/api/v1/sign-in/bot-check")
  const challenge = (await answer.json()) as Challenge
  const solution = await solveChallenge({ challenge, deriveKey })
  return btoa(JSON.stringify({ challenge, solution }))
}

/** What the server answers to somebody who asks for a code. */
export const askingForCode = async (
  request: APIRequestContext,
  phone: string,
) =>
  request.post("/api/v1/sign-in/code", {
    data: { phone, botCheck: await solveBotCheck(request) },
  })

async function askForCode(page: Page, phone: string) {
  await expect(await askingForCode(page.request, phone)).toBeOK()
}

/** Asks for codes for this number from other browsers, until it gets no more. */
export async function useUpCodes(page: Page, phone: string) {
  const browser = page.context().browser()!
  await expect(async () => {
    const stranger = await browser.newPage()
    const answer = await askingForCode(stranger.request, phone)
    await stranger.close()
    expect(answer.status()).toBe(429)
  }).toPass({ intervals: [0] })
}

const checkCode = async (page: Page, number: string) =>
  send(page, "/sign-in/code/check", {
    code: await codeFor(page.request, number),
  })

/** Makes an account, without the screens. The page then belongs to somebody who is signed in. */
export async function signUp(page: Page, number = newNumber()) {
  await askForCode(page, number)
  await checkCode(page, number)
  await send(page, "/sign-up", { isAdult: true, pin: PIN })
  return number
}

/** Answers in the server's place that something isn't possible now. */
export const refuse = (
  route: Route,
  status: number,
  problem: string,
  retryAfter?: number,
) =>
  route.fulfill({
    status,
    contentType: "application/problem+json",
    headers: retryAfter ? { "retry-after": String(retryAfter) } : {},
    json: { type: `/problems/${problem}`, title: problem, status },
  })

/** Signs in to an account that is there already, without the screens. The page is then another phone. */
export async function signIn(page: Page, number: string) {
  await askForCode(page, number)
  await checkCode(page, number)
  await send(page, "/sign-in", { pin: PIN })
}

/** What the server finds a customer by: a keyed hash, whose key for a developer's computer is public. */
function lookupOf(number: string) {
  const settings = resolve(
    root,
    "src/Payzo.Server/appsettings.Development.json",
  )
  const [, secret] = /"Hashing": "([^"]+)"/.exec(
    readFileSync(settings, "utf8"),
  )!
  const key = hkdfSync(
    "sha256",
    Buffer.from(secret!, "base64"),
    "",
    "phone-lookup",
    32,
  )
  return createHmac("sha256", Buffer.from(key))
    .update(`+963${number}`)
    .digest("hex")
    .toUpperCase()
}

/**
 * Locks this customer's phones on the server, as five minutes without use do. Nobody can move the
 * server's clock from here, but a phone without a time of last use is locked too.
 */
export function lockOnServer(number: string) {
  const changed = compose(
    ...["exec", "-T", "postgres", "psql", "-U", "postgres", "payzo", "-c"],
    `update accounts.sessions set active_at = null where customer_id =
      (select id from accounts.customers where phone_lookup = '${lookupOf(number)}')`,
  )
  expect(changed).toMatch(/^UPDATE [1-9]/)
}

/** Ends the pause after too many wrong PINs, for which people have to wait. */
export function endPinPause(number: string) {
  const changed = compose(
    ...["exec", "-T", "postgres", "psql", "-U", "postgres", "payzo", "-c"],
    `with customer as (
        update accounts.customers set pin_paused_until = null
        where phone_lookup = '${lookupOf(number)}' returning id
      )
      update accounts.sessions set pin_paused_until = null
      where customer_id in (select id from customer)`,
  )
  expect(changed).toMatch(/^UPDATE [1-9]/)
}

/** What an open app asks every few seconds by itself. */
export const ARRIVALS = "**/api/v1/arrivals*"

/**
 * From now on this page hears here, and not from the server, that nothing has arrived. Otherwise it would soon notice by that question
 * that the server has locked it or signed it out, before whatever the test is about.
 */
export const noArrivals = (page: Page) =>
  page.route(ARRIVALS, (route) =>
    route.fulfill({ json: { arrivals: [], back: [] } }),
  )

/**
 * Opens the app for somebody who is signed in, and waits until it has also asked what it asks by itself after its first screen. Until
 * then it could notice without a tap that the server has locked it or signed it out. After that, only a tap shows it that.
 */
export async function openApp(page: Page, address = "/") {
  await noArrivals(page)
  const last = page.waitForResponse("**/api/v1/notifications")
  await page.goto(address)
  await last
}

/** Lets five minutes and a bit go by in the app. The page needs `page.clock.install()`. */
export const waitUntilLocked = (page: Page) => page.clock.fastForward("05:01")

/** Types a PIN on the keys of the screen. */
export async function tapPin(page: Page, pin = PIN) {
  for (const digit of pin)
    await page.getByRole("button", { name: digit, exact: true }).tap()
}

/** Makes an account the way a person does, in the app at this address, `until` the screen with this title. */
export async function signUpOnScreen(
  page: Page,
  number = newNumber(),
  address = "/",
  { until = "أهلاً بك في بايزو" } = {},
) {
  await page.goto(address)
  await start(page)
  await page.getByLabel("رقم الهاتف").fill(number)
  await page.getByRole("button", { name: "أرسل الرمز" }).tap()
  const code = page.getByLabel("الرمز")
  await expect(code).toBeFocused()
  await code.fill(await codeFor(page.request, number))
  await page.getByRole("button", { name: "نعم، عمري 18" }).tap()
  await page.getByRole("heading", { name: "اختر رقماً سرياً" }).waitFor()
  await tapPin(page)
  await page.getByRole("heading", { name: "أعد كتابة" }).waitFor()
  await tapPin(page)
  await page.getByRole("heading", { name: until, level: 1 }).waitFor()
  return number
}

/** The bank's own pages. In the test stack they have another address, on another site. */
export const atTheBank = /^http:\/\/test-bank\.localhost:/

/** Chooses a bank and approves the link with the PIN. The bank's own page comes next. */
export async function goToBank(page: Page, bank = "بنك الياسمين التجريبي") {
  await page.getByRole("button", { name: bank }).tap()
  await page.getByRole("heading", { name: "اكتب رقمك السري" }).waitFor()
  await tapPin(page)
}

/** The way from Home to the list of banks. The first account begins there, and every other one in Me. */
export async function chooseToLink(page: Page) {
  await page.getByRole("heading", { level: 1 }).waitFor()
  const first = page.getByRole("link", { name: "اربط حسابي" })
  if (await first.isVisible()) return first.tap()
  await page.getByRole("link", { name: "ملفي" }).tap()
  await page.getByRole("link", { name: "اربط حساباً آخر" }).tap()
}

/** Links a test account the way a person does, from Home to the bank's pages and back. */
export async function linkOnScreen(page: Page, bank = "بنك الياسمين التجريبي") {
  await chooseToLink(page)
  await goToBank(page, bank)
  await page.waitForURL(atTheBank)
  await page.getByRole("button", { name: /^افتح حساباً تجريبياً/ }).tap()
  await page.getByRole("button", { name: "أوافق" }).tap()
  await page.getByRole("status").filter({ hasText: "تم ربط حسابك." }).waitFor()
}

/** Opens every screen for somebody who isn't signed in, and runs `check` on each. */
export async function throughSignIn(
  page: Page,
  check: (screen: string) => Promise<void> = () => Promise.resolve(),
) {
  const opened = async (path: string) => {
    await expect(page).toHaveURL(path)
    await page.getByRole("heading", { level: 1 }).waitFor()
    await check(path)
  }
  const open = async (path: string) => {
    await page.goto(path)
    await opened(path)
  }

  await open("/welcome")
  await open("/sign-in")
  const number = newNumber()
  await askForCode(page, number)
  await open("/sign-in/code")
  await checkCode(page, number)
  await open("/sign-in/age")
  await open("/sign-in/too-young")
  await page.goto("/sign-in/age")
  await page.getByRole("button").first().tap()
  await opened("/sign-in/new-pin")

  await send(page, "/sign-up", { isAdult: true, pin: PIN })
  await page.context().clearCookies()
  await askForCode(page, number)
  await checkCode(page, number)
  await open("/sign-in/pin")
}

/** The usual `test`, but `page` belongs to a new customer who is signed in. */
export const test = base.extend({
  page: async ({ page }, use) => {
    await signUp(page)
    await use(page)
  },
})
