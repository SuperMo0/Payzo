import { expect, type Page, test } from "@playwright/test"
import { goToBank, newNumber, start, tapPin } from "../customer.ts"
import {
  button,
  endsWith,
  pinIsWanted,
  tapKeys,
  title,
  upToPin,
} from "../paying.ts"

/** Signs up with a made-up number and the code that the page shows, and links an account at the test bank. */
async function visit(page: Page) {
  const number = newNumber()
  await page.goto("/")
  await start(page)
  await expect(page.getByText("هذا عرض تجريبي")).toBeVisible()
  await page.getByLabel("رقم الهاتف").fill(number)
  await page.getByRole("button", { name: "أرسل الرمز" }).tap()
  const text = page.getByText("رمزك هو")
  await page
    .getByLabel("الرمز")
    .fill(/\d{6}/.exec(await text.innerText({ timeout: 15_000 }))![0])
  await page.getByRole("button", { name: "نعم، عمري 18" }).tap()
  await expect(title(page)).toHaveText("اختر رقماً سرياً")
  await tapPin(page)
  await expect(title(page)).toHaveText("أعد كتابة الرقم السري")
  await tapPin(page)
  await expect(title(page)).toHaveText("أهلاً بك في بايزو")

  await page.getByRole("link", { name: "اربط حسابي" }).tap()
  await goToBank(page)
  await page.getByRole("button", { name: /^افتح حساباً تجريبياً/ }).tap()
  await page.getByRole("button", { name: "أوافق" }).tap()
  await expect(page.locator("[data-slot=amount]").first()).toHaveText(
    "250,000 ل.س",
  )
  const name = (await title(page).innerText()).replace("أهلاً ", "")
  return { page, number, name }
}

test("two visitors sign up, link a bank, and one sends the other money", async ({
  browser,
}) => {
  const [me, other] = await Promise.all([
    browser.newPage().then(visit),
    browser.newPage().then(visit),
  ])

  await upToPin(me.page, other, "1250")
  await tapPin(me.page)
  await endsWith(me.page, "وصلت!")
  await me.page.getByRole("link", { name: "تم", exact: true }).tap()

  const newest = other.page.getByRole("main").getByRole("listitem").first()
  await expect(newest).toContainText(me.name)
  await expect(newest).toContainText("1,250")
  await expect(other.page.locator("[data-slot=amount]").first()).toHaveText(
    "251,250 ل.س",
  )
})

test("a visitor saves the picture of their code, and another one scans it and pays", async ({
  browser,
}) => {
  const [me, other] = await Promise.all([
    browser.newPage().then(visit),
    browser.newPage().then(visit),
  ])

  await other.page.getByRole("link", { name: "استلام" }).tap()
  const saving = other.page.waitForEvent("download")
  await other.page.getByRole("button", { name: "حفظ صورة رمزي" }).tap()
  const theirs = await (await saving).path()

  await me.page.getByRole("link", { name: "مسح" }).tap()
  await me.page.getByLabel("من صورة").setInputFiles(theirs)
  await expect(me.page.getByText("هل هذا من تقصده؟")).toBeVisible()
  await expect(me.page.getByRole("status").getByText(other.name)).toBeVisible()
  await button(me.page, "متابعة").tap()
  await expect(title(me.page)).toHaveText(`إلى${other.name}`)
  await tapKeys(me.page, "300")
  await button(me.page, "متابعة").tap()
  await pinIsWanted(me.page)
  await tapPin(me.page)
  await endsWith(me.page, "وصلت!")

  // Its page has taken the place of the code there.
  await expect(title(other.page)).toContainText(me.name)
  await expect(other.page.getByRole("main")).toContainText("+300")
})

test("nobody reaches what is behind the demo", async ({ request, baseURL }) => {
  const bank = new URL(baseURL!)
  bank.hostname = `bank.${bank.hostname}`
  for (const address of [
    "/api/v1/developer/inbox", // the codes of everybody
    "/api/v1/telegram/reports",
    `${bank.origin}/controls`, // makes the bank difficult
    `${bank.origin}/payments`, // the door for servers, which wants a certificate
    `${bank.origin}/keys-of-payzo`,
  ])
    expect((await request.get(address)).status(), address).toBe(404)

  // The door for banks: not at the address for people, and its own port can't be reached.
  const message = {
    data: "a.b.c",
    headers: { "Content-Type": "application/jwt" },
  }
  const door = "/api/v1/bank-messages/test-banks"
  expect((await request.post(door, message)).status()).toBe(404)
  const inside = new URL(door, baseURL)
  inside.port = "8444"
  await expect(
    request.post(inside.href, { ...message, timeout: 10_000 }),
  ).rejects.toThrow(/ECONNREFUSED|[Tt]imeout|timed out/)
})
