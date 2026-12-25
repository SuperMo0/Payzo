import { devices, expect, type Page } from "@playwright/test"
import { lockOnServer, refuse, signUp, tapPin } from "../customer.ts"
import { inInbox } from "../inbox.ts"
import { payQuietly, somebodyElse, withBank } from "../paying.ts"
import { newKey, onServer, test } from "../push.ts"
import { openAndKeep } from "../release-server.ts"

// Only the whole Chromium has notifications. The small one of the other tests says no to everything.
test.use({ channel: "chromium" })

const PAGE = "/me/notifications"
const PHONE = "**/api/v1/notifications/phone"

const main = (page: Page) => page.getByRole("main")
const title = (page: Page) => page.getByRole("heading", { level: 1 })
const switchHere = (page: Page) =>
  page.getByRole("switch", { name: "إشعارات بايزو" })
const row = (page: Page) =>
  page.getByRole("link", { name: "الإشعارات والإيصالات" })
const alert = (page: Page) => main(page).getByRole("alert")

/** The page has asked the server and the browser how things stand. */
async function openPage(page: Page, address = PAGE) {
  await page.goto(address)
  await expect(title(page)).toHaveText("الإشعارات والإيصالات")
}

async function switchOn(
  page: Page,
  phone: { answer: (yes: "granted") => Promise<void> },
) {
  await switchHere(page).tap()
  await phone.answer("granted")
  await expect(switchHere(page)).toBeChecked()
}

/** The app has started, and has said what it has to say to the server. */
async function openAppAndWait(page: Page, address = "/") {
  const asked = page.waitForResponse("**/api/v1/notifications")
  await page.goto(address)
  await asked
  await page.waitForLoadState("networkidle")
}

test("a tap switches them on, and from then on this phone hears of money that arrives", async ({
  browser,
  page,
  phone,
  request,
}) => {
  test.slow() // two people link a bank
  const recipient = await withBank(page)
  await page.getByRole("link", { name: "ملفي" }).tap()
  await expect(row(page)).toContainText("متوقفة على هذا الهاتف")
  await row(page).tap()
  await expect(switchHere(page)).not.toBeChecked()
  expect(phone.asked).toEqual([]) // nothing asks before somebody wants it

  await switchHere(page).tap()
  await expect(switchHere(page)).toHaveAttribute("aria-busy", "true")
  await expect(switchHere(page)).not.toBeChecked()
  await switchHere(page).tap() // twice, by mistake
  await phone.answer("granted")

  await expect(switchHere(page)).toBeChecked()
  expect(phone.asked).toEqual(["after a tap"])
  expect((await onServer(page)).isOnHere).toBe(true)
  await page.getByRole("link", { name: "ملفي" }).tap()
  await expect(row(page)).toContainText("مفعّلة")

  const payer = await somebodyElse(browser)
  const payment = await payQuietly(payer.page, recipient.number, 150_000)
  const { Subject, Text } = await inInbox(request, payment)
  expect(Subject).toContain("أموال تجريبية: وصلتك")
  expect(Text).toContain(payer.name)
  expect(Text).toContain(`"navigate":"http://localhost/activity/${payment}"`)
})

test("whoever says no reads how to allow it, and is never asked again by itself", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await switchHere(page).tap()
  await phone.answer("denied")

  await expect(main(page)).toContainText("هاتفك يحجب إشعارات بايزو")
  await expect(switchHere(page)).toBeHidden()
  await page.reload()
  await expect(main(page)).toContainText("هاتفك يحجب إشعارات بايزو")
  expect(phone.asked).toHaveLength(1)
  expect((await onServer(page)).isOnHere).toBe(false)

  // They allow it in the settings of the phone. The page notices, and leaves the rest to them.
  await phone.set("granted")
  await expect(switchHere(page)).not.toBeChecked()
  expect(phone.subscription).toBeUndefined()
  await switchHere(page).tap()
  await expect(switchHere(page)).toBeChecked()
  expect(phone.asked).toHaveLength(1)
})

test("a question that nobody answers leaves them off, and the next tap asks again", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await switchHere(page).tap()
  await phone.answer("prompt")
  await expect(alert(page)).toContainText("لم يحصل بايزو على إذن بعد")
  await expect(switchHere(page)).not.toBeChecked()

  await switchOn(page, phone)
  await expect(alert(page)).toBeHidden()
  expect(phone.asked).toEqual(["after a tap", "after a tap"])
})

test("whoever switches them off here hears nothing, and no start of the app switches them on again", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await switchOn(page, phone)

  await switchHere(page).tap()
  await expect(switchHere(page)).not.toBeChecked()
  expect(phone.subscription).toBeUndefined()
  expect((await onServer(page)).isOnHere).toBe(false)

  for (const address of ["/", PAGE]) await openAppAndWait(page, address)
  await expect(switchHere(page)).not.toBeChecked()
  expect(phone.subscription).toBeUndefined()
  expect((await onServer(page)).isOnHere).toBe(false)
  expect(phone.asked).toHaveLength(1)
})

test("a phone that was switched off elsewhere stays off, and its browser forgets the address", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await switchOn(page, phone)
  await expect(
    await page.request.delete("/api/v1/notifications/phone"),
  ).toBeOK()

  await openAppAndWait(page)
  await expect.poll(() => phone.subscription).toBeUndefined()
  expect((await onServer(page)).isOnHere).toBe(false)
})

test("without a connection the switch stays where it was, and says what to do", async ({
  context,
  page,
  phone,
}) => {
  await openAndKeep(page, PAGE)
  await context.setOffline(true)
  await switchHere(page).tap()
  await phone.answer("granted")
  await expect(alert(page)).toContainText("تعذّر الاتصال ببايزو الآن")
  await expect(switchHere(page)).not.toBeChecked()
  expect(phone.subscription).toBeUndefined() // nothing is half on

  await context.setOffline(false)
  await switchHere(page).tap()
  await expect(switchHere(page)).toBeChecked()

  await context.setOffline(true)
  await switchHere(page).tap()
  await expect(alert(page)).toContainText("تعذّر الاتصال ببايزو الآن")
  await expect(switchHere(page)).toBeChecked()
  expect(phone.subscription).toBeDefined()
})

test("an answer that gets lost doesn't leave them half on", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await page.route(
    PHONE,
    async (route) => {
      await route.fetch() // it got through
      await route.abort()
    },
    { times: 1 },
  )
  await switchOn(page, phone)
  expect(phone.subscription).toBeDefined()
  expect((await onServer(page)).isOnHere).toBe(true)
})

test("if Payzo refuses after the phone has said yes, the phone forgets it again", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await page.route(
    PHONE,
    (route) => refuse(route, 400, "unknown-push-service"),
    { times: 1 },
  )
  await switchHere(page).tap()
  await phone.answer("granted")
  await expect(alert(page)).toContainText(
    "لا يستطيع بايزو إرسال الإشعارات إلى هذا المتصفح",
  )
  await expect(switchHere(page)).not.toBeChecked()
  expect(phone.subscription).toBeUndefined()

  phone.isServiceDown = true
  await switchHere(page).tap()
  await expect(alert(page)).toContainText("تعذّر تشغيل الإشعارات الآن")
  await expect(switchHere(page)).not.toBeChecked()
})

test("while they are on, each start of the app says where they go now, without a question", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await switchOn(page, phone)
  phone.move()

  const sent = page.waitForRequest(
    (request) => request.method() === "PUT" && request.url().endsWith("/phone"),
  )
  await openAppAndWait(page)

  expect((await sent).postDataJSON()).toMatchObject({
    subscription: { endpoint: phone.subscription!.endpoint },
  })
  expect(phone.asked).toHaveLength(1)
})

test("with a new key of Payzo's, the phone switches over by itself", async ({
  page,
  phone,
}) => {
  // The first answer comes from a server that still has the key from before.
  await page.route(
    "**/api/v1/notifications",
    async (route) => {
      const answer = await route.fetch()
      const json = (await answer.json()) as object
      await route.fulfill({ json: { ...json, pushKey: newKey() } })
    },
    { times: 1 },
  )
  await page.goto(PAGE)
  await switchOn(page, phone)

  const { isOnHere, pushKey } = await onServer(page)
  expect(isOnHere).toBe(true)
  expect(phone.key).toBe(pushKey)
})

test("signing out ends them on this phone, and whoever signs in next starts without", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await switchOn(page, phone)
  phone.neverEnds = true // the browser is slow about it, and nobody waits for that

  await page.getByRole("link", { name: "ملفي" }).tap()
  await page.getByRole("button", { name: "تسجيل الخروج" }).tap()
  await page
    .getByRole("alertdialog")
    .getByRole("button", { name: "تسجيل الخروج" })
    .tap()
  await expect(page).toHaveURL("/welcome")
  await expect.poll(() => phone.subscription).toBeUndefined()

  phone.neverEnds = false
  await signUp(page)
  await openAppAndWait(page, PAGE)
  await expect(switchHere(page)).not.toBeChecked()
  expect(phone.asked).toHaveLength(1)
})

test("a phone that somebody else signs in to forgets the notifications of the one before", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await switchOn(page, phone)
  await signUp(page) // the first one never signed out

  await openAppAndWait(page)
  await expect.poll(() => phone.subscription).toBeUndefined()
  expect((await onServer(page)).isOnHere).toBe(false)
})

test("whoever can't sign out without a connection still gets them", async ({
  context,
  page,
  phone,
}) => {
  await openPage(page)
  await switchOn(page, phone)
  await page.getByRole("link", { name: "ملفي" }).tap()
  await page.getByRole("button", { name: "تسجيل الخروج" }).tap()
  const dialog = page.getByRole("alertdialog")
  await dialog.waitFor()
  await context.setOffline(true)
  await dialog.getByRole("button", { name: "تسجيل الخروج" }).tap()

  await expect(alert(page)).toContainText("لم تخرج من حسابك بعد")
  expect(phone.subscription).toBeDefined()
})

test("a second window that opens in the middle of it doesn't undo it", async ({
  context,
  page,
  phone,
}) => {
  await openPage(page)
  let letGo = () => {}
  const held = new Promise<void>((resolve) => (letGo = resolve))
  await page.route(PHONE, async (route) => {
    await held
    await route.continue()
  })
  await switchHere(page).tap()
  await phone.answer("granted")
  await expect.poll(() => phone.subscription).toBeDefined()

  const second = await context.newPage()
  await second.goto("/")
  await second.waitForLoadState("networkidle")
  letGo()

  await expect(switchHere(page)).toBeChecked()
  await second.goto(PAGE)
  await expect(switchHere(second)).toBeChecked()
  expect(phone.subscription).toBeDefined()
  expect((await onServer(page)).isOnHere).toBe(true)
})

test("while another window hangs, a tap says so instead of waiting in silence", async ({
  context,
  page,
  phone,
}) => {
  await openPage(page)
  const other = await context.newPage()
  await other.goto("/manifest.webmanifest")
  await other.evaluate(() => {
    void navigator.locks.request(
      "payzo.notifications",
      () => new Promise(() => undefined),
    )
  })

  await switchHere(page).tap()
  await phone.answer("granted")
  await expect(alert(page)).toContainText("نافذة أخرى من بايزو", {
    timeout: 8_000,
  })
  await expect(switchHere(page)).not.toBeChecked()
  expect(phone.subscription).toBeUndefined()

  await other.close()
  await switchHere(page).tap()
  await expect(switchHere(page)).toBeChecked()
})

test("a start of the app that Payzo doesn't answer changes nothing", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await switchOn(page, phone)
  const NOTIFICATIONS = "**/api/v1/notifications"
  for (const answer of ["refused", "lost"] as const) {
    await page.route(NOTIFICATIONS, (route) =>
      answer === "lost" ? route.abort() : route.fulfill({ status: 500 }),
    )
    const asked = page.waitForRequest(NOTIFICATIONS)
    await page.goto("/")
    await asked
    await page.waitForLoadState("networkidle")
    expect(phone.subscription, answer).toBeDefined()
    await page.unroute(NOTIFICATIONS)
  }
  await openPage(page)
  await expect(switchHere(page)).toBeChecked()
})

test("a locked app asks for the PIN first, and the start of the app waits for that", async ({
  page,
  phone,
}) => {
  const number = await signUp(page)
  await openPage(page)
  await switchOn(page, phone)
  phone.move()
  lockOnServer(number)

  await page.goto("/")
  await expect(title(page)).toContainText("بايزو")
  const sent = page.waitForRequest(
    (request) => request.method() === "PUT" && request.url().endsWith("/phone"),
  )
  await tapPin(page)
  expect((await sent).postDataJSON()).toMatchObject({
    subscription: { endpoint: phone.subscription!.endpoint },
  })
})

test("people choose what they hear of, for all their phones", async ({
  context,
  page,
}) => {
  await openPage(page)
  const received = page.getByRole("switch", { name: "مال يصل إليك" })
  const returned = page.getByRole("switch", { name: "مال يعود إليك" })
  await expect(received).toBeChecked()
  await expect(returned).toBeChecked()
  await expect(main(page)).toContainText(
    "الإشعارات متوقفة على هذا الهاتف، فلن ترى شيئاً منها هنا.",
  )

  // One right after the other: the second one doesn't take the first one back.
  await received.tap()
  await returned.tap()
  await expect(received).not.toBeChecked()
  await expect
    .poll(async () => {
      const { moneyReceived, moneyReturned } = await onServer(page)
      return [moneyReceived, moneyReturned]
    })
    .toEqual([false, false])
  await received.press("Space")
  await expect(received).toBeChecked()
  await page.reload()
  await expect(received).toBeChecked()
  await expect(returned).not.toBeChecked()

  await context.setOffline(true)
  await returned.tap()
  await expect(alert(page)).toContainText("تعذّر الاتصال ببايزو الآن")
  await expect(returned).not.toBeChecked()
})

test("messages follow the language of the app, also if that didn't get through at first", async ({
  context,
  page,
}) => {
  await openAppAndWait(page, "/me")
  await page.getByLabel("English").tap()
  await expect(title(page)).toHaveText("Me")
  await expect.poll(async () => (await onServer(page)).language).toBe("en")

  await context.setOffline(true)
  await page.getByLabel("العربية").tap()
  await expect(title(page)).toHaveText("ملفي")
  await context.setOffline(false)
  await openAppAndWait(page)
  await expect.poll(async () => (await onServer(page)).language).toBe("ar")
})

test("a browser that can't show notifications has no switch, and says so", async ({
  page,
}) => {
  await page.addInitScript(() => {
    Reflect.deleteProperty(window, "PushManager")
  })
  await openPage(page)
  await expect(main(page)).toContainText(
    "لا يستطيع هذا الهاتف أو المتصفح عرض الإشعارات",
  )
  await expect(switchHere(page)).toBeHidden()
})

test.describe("on an iPhone, in the browser", () => {
  test.use({ userAgent: devices["iPhone 15"].userAgent })

  test("the page says that the app belongs on the home screen, and shows how", async ({
    page,
    phone,
  }) => {
    await openPage(page)
    await expect(main(page)).toContainText(
      "تصل الإشعارات إلى تطبيق بايزو على الشاشة الرئيسية فقط",
    )
    await expect(switchHere(page)).toBeHidden()
    await main(page)
      .getByRole("button", { name: "أضف بايزو إلى تطبيقاتك" })
      .tap()
    await expect(page.getByRole("dialog").getByRole("listitem")).toHaveCount(3)
    expect(phone.asked).toEqual([])
  })

  test("inside another app, it says to open Safari first", async ({ page }) => {
    await page.addInitScript(() => {
      Reflect.deleteProperty(Navigator.prototype, "serviceWorker")
    })
    await openPage(page)
    await main(page)
      .getByRole("button", { name: "أضف بايزو إلى تطبيقاتك" })
      .tap()
    await expect(page.getByRole("dialog")).toContainText("افتح بايزو في سفاري")
  })
})

test.describe("the offer on Home", () => {
  const CARD = "اعرف فور وصول المال"
  const card = (page: Page) =>
    page
      .locator("[data-slot=card]")
      .filter({ has: page.getByRole("heading", { name: CARD }) })
  const INSTALL = "أضف بايزو إلى تطبيقاتك"

  /** Somebody who has linked an account. */
  const withAccount = async (page: Page) => {
    const id = "01938f00-0000-7000-8000-000000000001"
    await page.route("**/api/v1/linked-accounts", (route) =>
      route.fulfill({
        json: [
          {
            ...{ id, bank: "بنك الياسمين التجريبي", ending: "4417" },
            ...{ name: "رامي الخطيب", showsBalance: true },
            ...{ receives: true, canReceive: true, isChosen: true },
          },
        ],
      }),
    )
    await page.route(`**/api/v1/linked-accounts/${id}/balance`, (route) =>
      route.fulfill({ json: { amount: 12_450_000, currency: "SYP" } }),
    )
  }

  test("it comes once there is an account, and one tap asks", async ({
    page,
    phone,
  }) => {
    await openAppAndWait(page)
    await expect(card(page)).toBeHidden()

    await withAccount(page)
    await page.goto("/")
    await card(page).getByRole("button", { name: "تشغيل الإشعارات" }).dblclick()
    await phone.answer("granted")
    await expect(
      main(page).getByRole("status").filter({ hasText: "الإشعارات مفعّلة" }),
    ).toBeVisible()
    expect(phone.asked).toEqual(["after a tap"])
    expect((await onServer(page)).isOnHere).toBe(true)

    await openAppAndWait(page)
    await expect(card(page)).toBeHidden()
  })

  test("whoever puts it away isn't offered it again, and finds it in Me", async ({
    page,
    phone,
  }) => {
    await withAccount(page)
    await page.goto("/")
    await card(page).getByRole("button", { name: "إخفاء" }).tap()
    await expect(card(page)).toBeHidden()
    await expect(main(page)).toBeFocused()

    await openAppAndWait(page)
    await expect(card(page)).toBeHidden()
    await page.getByRole("link", { name: "ملفي" }).tap()
    await row(page).tap()
    await expect(switchHere(page)).not.toBeChecked()
    expect(phone.asked).toEqual([])
  })

  test("whoever says no there reads where to go on", async ({
    page,
    phone,
  }) => {
    await withAccount(page)
    await page.goto("/")
    await card(page).getByRole("button", { name: "تشغيل الإشعارات" }).tap()
    await phone.answer("denied")
    await expect(card(page).getByRole("alert")).toContainText(
      "هاتفك يحجب إشعارات بايزو",
    )
    await card(page).getByRole("link", { name: "كيف أسمح بها؟" }).tap()
    await expect(page).toHaveURL(PAGE)

    await openAppAndWait(page)
    await expect(card(page)).toBeHidden()
  })

  test("a phone that said no before has no offer", async ({ page, phone }) => {
    await phone.set("denied")
    await withAccount(page)
    await openAppAndWait(page)
    await expect(card(page)).toBeHidden()
  })

  test.describe("on an iPhone", () => {
    test.use({ userAgent: devices["iPhone 15"].userAgent })

    test("it never stands beside the one for adding the app, and leads to the same guide", async ({
      page,
      phone,
    }) => {
      await withAccount(page)
      await openAppAndWait(page)
      const install = page.getByRole("heading", { name: INSTALL })
      await expect(install).toBeVisible()
      await expect(card(page)).toBeHidden()

      await page.getByRole("button", { name: "إخفاء" }).tap()
      await expect(install).toBeHidden()
      await expect(card(page)).toBeHidden() // one offer at a time is enough

      await openAppAndWait(page)
      await expect(card(page)).toContainText(
        "تصل الإشعارات إلى تطبيق بايزو على الشاشة الرئيسية فقط",
      )
      await card(page).getByRole("button", { name: "كيف أضيفه؟" }).tap()
      await expect(page.getByRole("dialog").getByRole("listitem")).toHaveCount(
        3,
      )
      expect(phone.asked).toEqual([])
    })
  })
})

test("nothing about a phone's address stays in the browser", async ({
  page,
  phone,
}) => {
  await openPage(page)
  await switchOn(page, phone)
  await openAppAndWait(page)
  const kept = await page.evaluate(async () => {
    const found = [
      JSON.stringify([
        Object.entries(localStorage),
        Object.entries(sessionStorage),
      ]),
    ]
    for (const name of await caches.keys())
      for (const { url } of await (await caches.open(name)).keys())
        found.push(url)
    return found.join() + JSON.stringify(await indexedDB.databases())
  })
  const { endpoint, keys } = phone.subscription!
  for (const secret of [endpoint, keys.auth, keys.p256dh])
    expect(kept).not.toContain(secret)
  expect(kept).toContain("payzo.signed-in-here") // so it looked at the right place
  expect(kept).not.toContain("/api/")
})
