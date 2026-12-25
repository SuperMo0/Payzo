import { randomBytes } from "node:crypto"
import { expect } from "@playwright/test"
import { PIN } from "../customer.ts"
import { codeFrom, inInbox } from "../inbox.ts"
import { payQuietly, somebodyElse, test, withBank } from "../paying.ts"

/*
 * The whole way in the running stack: from the server through Kafka and the worker to a mailbox. On this computer that is the inbox.
 * switching-on.spec.ts has the same way to a phone, and receipts.spec.ts the screens for this one.
 */
test("whoever confirms an email address finds the receipt in the inbox of this computer", async ({
  page,
  browser,
  request,
}) => {
  const recipient = await somebodyElse(browser)
  const address = `somebody-${randomBytes(6).toString("hex")}@mail.example`
  const added = await recipient.page.request.put(
    "/api/v1/notifications/email",
    { data: { address, pin: PIN } },
  )
  await expect(added).toBeOK()
  const code = await codeFrom(request, address)
  const typed = await recipient.page.request.post(
    "/api/v1/notifications/email/code/check",
    { data: { code } },
  )
  await expect(typed).toBeOK()

  const payer = await withBank(page)
  const payment = await payQuietly(page, recipient.number, 150_000)

  const receipt = await inInbox(request, `to:${address}`, 2)
  expect(receipt.Subject).toBe("أموال تجريبية: وصلتك \u20661,500\u2069 ليرة")
  for (const part of [receipt.Text, receipt.HTML]) {
    expect(part).toContain(payer.name)
    expect(part).toContain(`http://localhost/activity/${payment}`)
  }
})
