import { type APIRequestContext, expect } from "@playwright/test"

type Message = { Subject: string; Text: string; HTML: string }

/** Asks the inbox of this computer for messages, until there are so many. Gives the newest one. */
export async function inInbox(
  request: APIRequestContext,
  query: string,
  count = 1,
) {
  const inbox = `${process.env.PAYZO_INBOX_URL}/api/v1`
  type Found = { messages: { ID: string }[] }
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
  return (await message.json()) as Message
}

/** The newest code that went to an email address. */
export async function codeFrom(
  request: APIRequestContext,
  address: string,
  count = 1,
) {
  const { Text } = await inInbox(request, `to:${address}`, count)
  return /(?<!\d)\d{6}(?!\d)/.exec(Text)![0]
}
