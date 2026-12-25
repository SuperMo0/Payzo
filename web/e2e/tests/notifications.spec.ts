import { createECDH, randomBytes } from "node:crypto"
import { type APIRequestContext, expect } from "@playwright/test"
import { PIN } from "../customer.ts"
import { payQuietly, somebodyElse, test, withBank } from "../paying.ts"

/** Asks the inbox of this computer for messages, until there are so many. The newest comes first. */
async function inInbox(request: APIRequestContext, query: string, count = 1) {
  const inbox = `${process.env.PAYZO_INBOX_URL}/api/v1`
  type Found = { messages: { ID: string; Subject: string }[] }
  let found: Found["messages"] = []
  await expect
    .poll(
      async () => {
        const search = await request.get(
          `${inbox}/search?query=${encodeURIComponent(query)}`,
        )
        found = ((await search.json()) as Found).messages
        return found.length
      },
      { timeout: 30_000 },
    )
    .toBe(count)
  const message = await request.get(`${inbox}/message/${found[0]!.ID}`)
  return (await message.json()) as {
    Subject: string
    Text: string
    HTML: string
  }
}

/*
 * The whole way in the running stack: from the server through Kafka and the worker to a phone. No screen switches notifications on
 * yet, so this does what one will do. On this computer, what would go to the phone goes to the inbox.
 */
test("money that arrives becomes a notification in the inbox of this computer", async ({
  page,
  browser,
  request,
}) => {
  const recipient = await somebodyElse(browser)
  const { pushKey } = (await (
    await recipient.page.request.get("/api/v1/notifications")
  ).json()) as { pushKey: string }
  const phone = createECDH("prime256v1")
  const answer = await recipient.page.request.put(
    "/api/v1/notifications/phone",
    {
      data: {
        pushKey,
        subscription: {
          endpoint: `https://fcm.googleapis.com/fcm/send/${randomBytes(20).toString("hex")}`,
          expirationTime: null,
          keys: {
            p256dh: phone.generateKeys("base64url"),
            auth: randomBytes(16).toString("base64url"),
          },
        },
      },
    },
  )
  await expect(answer).toBeOK()

  const payer = await withBank(page)
  const payment = await payQuietly(page, recipient.number, 150_000)

  const message = await inInbox(request, payment)
  expect(message.Subject).toContain("أموال تجريبية: وصلتك")
  expect(message.Text).toContain(payer.name)
  expect(message.Text).toContain(
    `"navigate":"http://localhost/activity/${payment}"`,
  )
})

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
  const { Text } = await inInbox(request, `to:${address}`)
  const [code] = /(?<!\d)\d{6}(?!\d)/.exec(Text)!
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
