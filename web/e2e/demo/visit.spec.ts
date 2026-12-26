import { expect, type Page, test } from "@playwright/test"
import { goToBank, newNumber, start, tapPin } from "../customer.ts"
import { endsWith, title, upToPin } from "../paying.ts"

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
})
