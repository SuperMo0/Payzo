import { randomInt } from "node:crypto"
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

/** The PIN of every customer here. */
export const PIN = "481516"

/** A Syrian mobile number that no other test has: nine digits after 0 or +963. */
export const newNumber = () =>
  `9${randomInt(3, 5)}${String(randomInt(10_000_000)).padStart(7, "0")}`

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

/** Types a PIN on the keys of the screen. */
export async function tapPin(page: Page, pin = PIN) {
  for (const digit of pin)
    await page.getByRole("button", { name: digit, exact: true }).tap()
}

/** Makes an account the way a person does, in the app at this address. */
export async function signUpOnScreen(
  page: Page,
  number = newNumber(),
  address = "/",
) {
  await page.goto(address)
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
  await page.getByRole("navigation").waitFor()
  return number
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

  await open("/sign-in")
  await base.step("with what stops a code, and the way around it", async () => {
    await page.route(
      "**/api/v1/sign-in/code",
      (route) => refuse(route, 429, "too-many-codes"),
      { times: 1 },
    )
    await page.getByRole("textbox").fill("0944123456")
    await page.keyboard.press("Enter")
    await expect(page.getByRole("textbox")).toHaveCount(2)
    await check("/sign-in")
  })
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
