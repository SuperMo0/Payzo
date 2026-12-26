import { expect, type Page } from "@playwright/test"
import { lockOnServer, signUp, tapPin } from "../customer.ts"
import { idOf, withPayments } from "../payments.ts"
import { message, test } from "../push.ts"
import { openAndKeep } from "../release-server.ts"

// Only the whole Chromium shows notifications.
test.use({ channel: "chromium" })

const PAYMENT = `/activity/${idOf(0)}`
const ARRIVED = /^وصلتك من\s*لمى حداد$/
const title = (page: Page) => page.getByRole("heading", { level: 1 })

/** No window of the app is open any more, and its service worker knows that. */
async function closeApp(page: Page) {
  await page.goto("about:blank")
  const [worker] = page.context().serviceWorkers()
  await expect
    .poll(() =>
      worker!.evaluate(async () => {
        const { clients } = globalThis as unknown as {
          clients: { matchAll: (which: object) => Promise<unknown[]> }
        }
        return (await clients.matchAll({ type: "window" })).length
      }),
    )
    .toBe(0)
}

test.beforeEach(async ({ page, phone, baseURL }) => {
  await phone.set("granted")
  await withPayments(page, { direction: "in", person: "لمى حداد" })
  await openAndKeep(page, `${baseURL!}/me`)
})

test("a message shows as Payzo wrote it, and a newer one about the same payment takes its place", async ({
  baseURL,
  page,
  phone,
  request,
}) => {
  await phone.deliver(message(baseURL! + PAYMENT))
  await expect.poll(phone.shown).toMatchObject([
    {
      title: "أموال تجريبية: وصلتك 1,500 ليرة",
      body: "من لمى حداد. المال في حسابك.",
      lang: "ar",
      dir: "rtl",
      tag: `payment-${idOf(0)}`,
    },
  ])

  await phone.deliver(
    message(baseURL! + PAYMENT, {
      title: "Test money: You got 1,500 lira",
      ...{ lang: "en", dir: "ltr" },
    }),
  )
  await expect
    .poll(phone.shown)
    .toMatchObject([{ title: "Test money: You got 1,500 lira", lang: "en" }])

  const { icon, badge } = (await phone.shown())[0]!
  for (const picture of [icon, badge])
    expect((await request.get(picture)).headers()["content-type"]).toBe(
      "image/png",
    )
  // Android keeps only the shape of the badge. If it were full, it would be a white square.
  expect(await shapeOf(page, badge)).toEqual({
    isOneColour: true,
    isFull: false,
  })
})

const shapeOf = (page: Page, address: string) =>
  page.evaluate(async (src) => {
    const image = new Image()
    image.src = src
    await image.decode()
    const { width, height } = image
    const canvas = new OffscreenCanvas(width, height).getContext("2d")!
    canvas.drawImage(image, 0, 0)
    const { data } = canvas.getImageData(0, 0, width, height)
    const colours = new Set<string>()
    let clear = 0
    for (let i = 0; i < data.length; i += 4)
      if (data[i + 3] === 255) colours.add(data.slice(i, i + 3).join())
      else if (data[i + 3] === 0) clear++
    return {
      isOneColour: colours.size === 1,
      isFull: clear < (width * height) / 4,
    }
  }, address)

test("a tap brings the open app to the front and to the payment, without loading it again", async ({
  baseURL,
  page,
  phone,
}) => {
  await page.evaluate("window.isTheSame = true")
  await phone.deliver(message(baseURL! + PAYMENT))
  await expect.poll(phone.shown).toHaveLength(1)

  const did = await phone.tapNotification()

  expect(did).toEqual({ opened: [], broughtToFront: 1 })
  await expect(page).toHaveURL(PAYMENT)
  await expect(title(page)).toHaveText(ARRIVED)
  expect(await page.evaluate("window.isTheSame")).toBe(true)
  expect(await phone.shown()).toEqual([])
})

test("a window that takes a while to wake up isn't loaded again", async ({
  baseURL,
  page,
  phone,
}) => {
  // The app hears of the tap two seconds later. A page that really stands still would hold up the service worker of the test too.
  await page.addInitScript(() => {
    navigator.serviceWorker.addEventListener("message", (event) => {
      if (!event.isTrusted) return
      event.stopImmediatePropagation()
      const { data, ports } = event as MessageEvent<unknown>
      const late = new MessageEvent("message", { data, ports: [...ports] })
      setTimeout(() => navigator.serviceWorker.dispatchEvent(late), 2_000)
    })
  })
  await openAndKeep(page, `${baseURL!}/me`)
  await page.evaluate("window.isTheSame = true")
  await phone.deliver(message(baseURL! + PAYMENT))
  await expect.poll(phone.shown).toHaveLength(1)

  await phone.tapNotification()

  await expect(page).toHaveURL(PAYMENT)
  await expect(title(page)).toHaveText(ARRIVED)
  expect(await page.evaluate("window.isTheSame")).toBe(true)
})

test("a tap also leads to the payment in a browser from before `URL.canParse`", async ({
  baseURL,
  context,
  page,
  phone,
}) => {
  const forget = () => Reflect.deleteProperty(URL, "canParse")
  await page.addInitScript(forget)
  await page.reload()
  await openAndKeep(page, `${baseURL!}/me`)
  await context.serviceWorkers()[0]!.evaluate(forget)
  await phone.deliver(message(baseURL! + PAYMENT))
  await expect.poll(phone.shown).toHaveLength(1)

  await phone.tapNotification()

  await expect(page).toHaveURL(PAYMENT)
})

test("a window that can't answer is loaded at the payment", async ({
  baseURL,
  page,
  phone,
}) => {
  await page.goto("/manifest.webmanifest") // a page of ours without the app in it
  await phone.deliver(message(baseURL! + PAYMENT))
  await expect.poll(phone.shown).toHaveLength(1)

  await phone.tapNotification()

  await expect(page).toHaveURL(PAYMENT)
  await expect(title(page)).toHaveText(ARRIVED)
})

test("a window that is closed before it answers is replaced by a new one", async ({
  baseURL,
  page,
  phone,
}) => {
  await page.goto("/manifest.webmanifest") // it can't answer
  await phone.deliver(message(baseURL! + PAYMENT))
  await expect.poll(phone.shown).toHaveLength(1)
  const asked = page.evaluate(
    () =>
      new Promise<void>((resolve) => {
        navigator.serviceWorker.onmessage = () => {
          resolve()
        }
      }),
  )

  const tapped = phone.tapNotification()
  await asked
  await page.goto("about:blank")

  expect((await tapped).opened).toEqual([baseURL! + PAYMENT])
})

test("without an open window, a tap opens one at the payment", async ({
  baseURL,
  page,
  phone,
}) => {
  await phone.deliver(message(baseURL! + PAYMENT))
  await expect.poll(phone.shown).toHaveLength(1)
  await closeApp(page)

  expect(await phone.tapNotification()).toEqual({
    opened: [baseURL! + PAYMENT],
    broughtToFront: 0,
  })
})

test("a tap on a locked phone leads to the PIN, and then to the payment", async ({
  baseURL,
  page,
  phone,
}) => {
  const number = await signUp(page)
  lockOnServer(number)
  await page.goto("/me")
  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
  await phone.deliver(message(baseURL! + PAYMENT))
  await expect.poll(phone.shown).toHaveLength(1)

  await phone.tapNotification()

  await expect(page).toHaveURL(PAYMENT)
  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
  await expect(page.getByText("لمى حداد")).toBeHidden()
  await tapPin(page)
  await expect(title(page)).toHaveText(ARRIVED)
  await expect(page).toHaveURL(PAYMENT)
})

for (const address of [
  "https://payzo.example.evil.example/activity/1",
  "//evil.example/activity/1",
  "javascript:alert(1)",
  "/me/pin", // ours, but nothing that Payzo sends
  "/activity/1/../../me/pin",
  "",
])
  test(`a tap leads to a payment or to the list of them, whatever the message says: "${address}"`, async ({
    baseURL,
    page,
    phone,
  }) => {
    await phone.deliver(message(address))
    await expect.poll(phone.shown).toHaveLength(1)
    await closeApp(page)

    const { opened } = await phone.tapNotification()

    expect(opened).toEqual([`${baseURL!}/activity`])
  })

for (const [what, text] of [
  ["isn't JSON", "Payzo"],
  ["has another form", JSON.stringify({ notification: { body: "?" } })],
  ["is empty", ""],
] as const)
  test(`a message that ${what} still shows something true`, async ({
    baseURL,
    page,
    phone,
  }) => {
    await phone.deliver(text)
    await expect.poll(phone.shown).toMatchObject([{ title: "بايزو · Payzo" }])
    const { body } = (await phone.shown())[0]!
    expect(body).toContain("هناك جديد يخص أموالك. افتح بايزو.")
    expect(body).toContain("Something happened with your money. Open Payzo.")

    await closeApp(page)
    expect((await phone.tapNotification()).opened).toEqual([
      `${baseURL!}/activity`,
    ])
  })
