import { randomInt } from "node:crypto"
import {
  type APIRequestContext,
  expect,
  type Page,
  test as base,
} from "@playwright/test"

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

const askForCode = (page: Page, phone: string) =>
  send(page, "/sign-in/code", { phone })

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

/** The bank's own pages. In the test stack they have another address, on another site. */
export const atTheBank = /^http:\/\/test-bank\.localhost:/

/** Links a test account the way a person does, from Home to the bank's pages and back. */
export async function linkOnScreen(page: Page, bank = "بنك الياسمين التجريبي") {
  await page.getByRole("link", { name: /^اربط حساب/ }).tap()
  await page.getByRole("button", { name: bank }).tap()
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
