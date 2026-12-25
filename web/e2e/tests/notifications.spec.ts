import { createECDH, randomBytes } from "node:crypto"
import { expect } from "@playwright/test"
import { payQuietly, somebodyElse, test, withBank } from "../paying.ts"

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

  const inbox = `${process.env.PAYZO_INBOX_URL}/api/v1`
  type Found = { messages: { ID: string; Subject: string }[] }
  let found: Found["messages"] = []
  await expect
    .poll(
      async () => {
        const search = await request.get(`${inbox}/search?query=${payment}`)
        found = ((await search.json()) as Found).messages
        return found.length
      },
      { timeout: 30_000 },
    )
    .toBe(1)
  expect(found[0]!.Subject).toContain("أموال تجريبية: وصلتك")
  const message = (await (
    await request.get(`${inbox}/message/${found[0]!.ID}`)
  ).json()) as { Text: string }
  expect(message.Text).toContain(payer.name)
  expect(message.Text).toContain(
    `"navigate":"http://localhost/activity/${payment}"`,
  )
})
