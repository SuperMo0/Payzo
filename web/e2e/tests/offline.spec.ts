import { devices, expect, type Page } from "@playwright/test"
import { SCREENS } from "../accessibility.ts"
import { ARRIVALS, FIRST_SCREEN, noArrivals } from "../customer.ts"
import { openAndKeep, test } from "../release-server.ts"

const OFFLINE =
  "أنت غير متصل بالإنترنت. ستتحدّث الشاشة وحدها عندما يعود الاتصال."
const notice = (page: Page) => page.getByRole("status").getByText(OFFLINE)
const welcome = (page: Page) =>
  page.getByRole("heading", { name: "أهلاً بك في بايزو" })
const unreachable = (page: Page) =>
  page.getByRole("heading", { name: "تعذّر الاتصال ببايزو الآن" })
const firstScreen = (page: Page) =>
  page.getByRole("heading", { name: FIRST_SCREEN })

/** The app looks for the connection from time to time. Here that time passes at once. */
const expectBackOnline = (page: Page) =>
  expect(async () => {
    await page.clock.fastForward("00:30")
    await expect(notice(page)).toBeHidden({ timeout: 1_000 })
  }).toPass()

/** The app asks for the connection, and gets an answer. */
const answeredLook = (page: Page, timeout = 5_000) =>
  page.waitForResponse((response) => response.request().method() === "HEAD", {
    timeout,
  })

/** Lets time pass, and says whether the app looked meanwhile and got an answer. */
async function looksWithin(page: Page, time: string) {
  const looked = answeredLook(page, 1_000).then(
    () => true,
    () => false,
  )
  await page.clock.runFor(time)
  return looked
}

/** What the phone says about its connection. The connection itself stays as it is. */
const phoneSays = (page: Page, word: "online" | "offline") =>
  page.evaluate((word) => {
    const value = word === "online"
    Object.defineProperty(navigator, "onLine", { configurable: true, value })
    dispatchEvent(new Event(word))
  }, word)

test("without internet, the app opens, says so, and carries on when it is back", async ({
  page,
  context,
  server,
}) => {
  await openAndKeep(page, server.url)
  await expect(notice(page)).toBeHidden()

  await context.setOffline(true)
  await expect(notice(page)).toBeVisible()
  await page.goto(server.url)
  await expect(unreachable(page)).toBeVisible()
  await expect(notice(page)).toBeVisible()
  // Whoever is signed in here has their app, and not a question about who they are.
  await expect(page.getByRole("navigation")).toBeVisible()

  await context.setOffline(false)
  await expect(welcome(page)).toBeVisible()
  await expect(notice(page)).toBeHidden()
})

test("if what keeps the app on the phone doesn't arrive, it comes with the next connection, and nobody notices", async ({
  page,
  context,
  server,
}) => {
  const file = "**/assets/releases-*.js"
  const problems: string[] = []
  page.on("pageerror", ({ message }) => problems.push(message))
  const isKept = () =>
    page.evaluate(
      async () => !!(await navigator.serviceWorker.getRegistration()),
    )
  const missed = page.waitForEvent("requestfailed", (request) =>
    request.url().includes("/assets/releases-"),
  )
  await page.route(file, (route) => route.abort())
  await page.goto(server.url)
  await missed
  await expect(welcome(page)).toBeVisible()
  expect(await isKept()).toBe(false)

  await page.unroute(file)
  await context.setOffline(true)
  await expect(notice(page)).toBeVisible()
  await context.setOffline(false)

  await expect.poll(isKept).toBe(true)
  expect(problems).toEqual([])
})

test("without internet, Home still has the logo in 3D, and no copy for old phones is kept", async ({
  page,
  context,
  server,
}) => {
  await openAndKeep(page, server.url)
  await context.setOffline(true)
  await page.goto(server.url)
  await expect(unreachable(page)).toBeVisible()

  await expect
    .poll(() =>
      page
        .locator("picture img")
        .evaluateAll((pictures: HTMLImageElement[]) =>
          pictures.map(({ naturalWidth }) => naturalWidth > 0),
        ),
    )
    .toEqual([true, true])
  const kept = await page.evaluate(async () => {
    const addresses = []
    for (const name of await caches.keys())
      for (const { url } of await (await caches.open(name)).keys())
        addresses.push(url)
    return addresses.join()
  })
  expect(kept).toMatch(/letters-light.+avif/)
  expect(kept).toMatch(/letters-dark.+avif/)
  expect(kept).not.toContain("webp")
})

test("whoever was signed out meanwhile learns it when the internet is back", async ({
  page,
  context,
  server,
}) => {
  await noArrivals(page) // or it would learn it at once
  await openAndKeep(page, server.url)
  await expect(await page.request.delete("/api/v1/session")).toBeOK()
  await context.setOffline(true)
  await page.goto(server.url)
  await expect(page.getByRole("navigation")).toBeVisible()
  await expect(notice(page)).toBeVisible()

  await context.setOffline(false)
  await expect(
    page.getByRole("heading", { name: "ما رقم هاتفك؟" }),
  ).toBeVisible()
  await expect(
    page.getByText("لحماية حسابك، عليك تسجيل الدخول من جديد."),
  ).toBeVisible()
  await expect(page.getByRole("navigation")).toBeHidden()
})

test("without internet, nobody is called signed out while the app can't know", async ({
  page,
  context,
  server,
}) => {
  await openAndKeep(page, server.url)
  // Safari does this after a week without a visit. The cookie stays, so they are still signed in.
  await page.evaluate(() => {
    localStorage.clear()
  })
  await context.setOffline(true)

  await page.goto(server.url)
  await expect(unreachable(page)).toBeVisible()
  await expect(notice(page)).toBeVisible()
  await expect(firstScreen(page)).toBeHidden()

  // The line promises that the screen carries on by itself.
  await context.setOffline(false)
  await expect(welcome(page)).toBeVisible()
})

test("without internet, the first screen says that it needs some, and then opens by itself", async ({
  page,
  context,
  server,
}) => {
  await context.clearCookies()
  await openAndKeep(page, server.url)
  await expect(firstScreen(page)).toBeVisible()
  await context.setOffline(true)

  for (const path of ["/", "/sign-in", "/welcome"]) {
    await page.goto(server.url + path)
    await expect(unreachable(page)).toBeVisible()
    await expect(notice(page)).toBeVisible()
    await expect(page.getByRole("navigation")).toBeHidden()
  }

  await context.setOffline(false)
  await expect(firstScreen(page)).toBeVisible()
  await expect(notice(page)).toBeHidden()
})

test("without internet, the address of a tab opens too, also one never seen before", async ({
  page,
  context,
  server,
}) => {
  await openAndKeep(page, server.url)
  await context.setOffline(true)

  for (const [path, title] of [
    ["/activity", "الحركات"],
    ["/me", "ملفي"],
    ["/pay/an-old-link", "هذه الصفحة غير موجودة"],
  ] as const) {
    await page.goto(server.url + path)
    await expect(
      page.getByRole("heading", { name: title, level: 1 }),
    ).toBeVisible()
    await expect(notice(page)).toBeVisible()
  }

  // The words of the other language are a file of their own.
  await page.goto(`${server.url}/me`)
  await page.getByRole("radio", { name: "English" }).check()
  await expect(page.getByText("You’re offline")).toBeVisible()
})

test("Wi-Fi that leads nowhere counts as no internet, whatever the phone says", async ({
  page,
  server,
}) => {
  await page.clock.install()
  await openAndKeep(page, `${server.url}/activity`)

  // Home asks the server for something, and hears nothing.
  server.reachable = false
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await expect(notice(page)).toBeVisible()
  expect(await page.evaluate("navigator.onLine")).toBe(true)

  server.reachable = true
  await expectBackOnline(page)
  await expect(welcome(page)).toBeVisible()

  // This screen shows nothing from the server, so the app has to find out by itself, both times.
  server.reachable = false
  await page.goto(`${server.url}/activity`)
  await expect(notice(page)).toBeVisible()
  server.reachable = true
  await expectBackOnline(page)
})

test("a connection that comes and goes is noticed every time", async ({
  page,
  context,
  server,
}) => {
  await page.clock.install()
  await openAndKeep(page, `${server.url}/activity`)
  await context.setOffline(true)
  await expect(notice(page)).toBeVisible()
  // After eight looks in vain, the app looks only every 30 seconds.
  for (let looks = 0; looks < 8; looks++) {
    await expect(async () => {
      const look = page.waitForEvent("requestfailed", {
        predicate: (request) => request.method() === "HEAD",
        timeout: 1_000,
      })
      await page.clock.runFor("00:30")
      await look
    }).toPass()
  }

  // Each of these gets less time than that.
  await context.setOffline(false)
  await expect(notice(page)).toBeHidden()
  await context.setOffline(true)
  await expect(notice(page)).toBeVisible()
})

test("an answer that still slips through doesn't hide that the connection is gone", async ({
  page,
  server,
}) => {
  await openAndKeep(page, `${server.url}/activity`)

  const slippedThrough = answeredLook(page)
  await phoneSays(page, "offline")
  expect((await slippedThrough).ok()).toBe(true)
  server.reachable = false

  await expect(notice(page)).toBeVisible()
})

test("a phone that wrongly says offline isn't believed, and the app asks less and less often", async ({
  page,
  server,
}) => {
  await page.clock.install()
  await openAndKeep(page, `${server.url}/activity`)
  const first = answeredLook(page)
  await phoneSays(page, "offline")
  await first
  for (const pause of ["00:01", "00:02", "00:04", "00:08", "00:16"])
    await expect.poll(() => looksWithin(page, pause)).toBe(true)
  // From now on it looks only every 30 seconds.
  expect(await looksWithin(page, "00:20")).toBe(false)
  await expect(notice(page)).toBeHidden()

  // A connection that is really lost is noticed before the 30 seconds are over.
  server.reachable = false
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await expect(notice(page)).toBeVisible()
  server.reachable = true
  await expectBackOnline(page)

  // Once the phone agrees, there is nothing left to ask.
  await phoneSays(page, "online")
  await expect.poll(() => looksWithin(page, "01:00")).toBe(false)
  await expect(notice(page)).toBeHidden()
})

test("requests that fail together ask once, and the app finds its way back online", async ({
  page,
  server,
}) => {
  await openAndKeep(page, `${server.url}/activity`)
  let looks = 0
  page.on("request", (request) => {
    if (request.method() === "HEAD") looks++
  })

  // Home asks for something, and the app tells the server that somebody uses it. All of it breaks off.
  server.held = (path) => path.startsWith("/api/")
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await expect.poll(() => server.holding).toBeGreaterThan(1)
  server.breakOff()
  server.holdNext("/")
  await expect.poll(() => server.holding).toBe(1)
  await expect(welcome(page)).toBeVisible()
  const together = looks

  const askedAgain = answeredLook(page)
  server.breakOff()
  await askedAgain
  await expect(notice(page)).toBeHidden()
  expect(together).toBe(1)
})

test("a question that fails late doesn't leave the app offline", async ({
  page,
  server,
}) => {
  // A screen that asks for nothing itself, and nobody answers what the app asks on every screen. Any other answer would say that the
  // app is online.
  await page.route(ARRIVALS, () => undefined)
  await openAndKeep(page, `${server.url}/pay/an-old-link`)
  server.reachable = false
  await phoneSays(page, "offline")
  await expect(notice(page)).toBeVisible()

  // The phone finds another network while the app still waits for an answer from the old one.
  server.holdNext("/")
  server.reachable = true
  await expect.poll(() => server.holding).toBe(1)
  await phoneSays(page, "online")
  await expect(notice(page)).toBeHidden()

  const askedAgain = answeredLook(page)
  server.breakOff()
  await askedAgain
  await expect(notice(page)).toBeHidden()
})

test("on a slow connection the app opens as it was kept, and isn't called offline", async ({
  page,
  server,
}) => {
  test.slow() // it waits for real time limits: two seconds for the page, then ten for the answer
  await openAndKeep(page, server.url)

  server.held = () => true
  await page.goto(server.url)
  await expect(page.getByRole("navigation")).toBeVisible()
  // The app stops waiting for the answer, and offers to try again.
  await expect(page.getByRole("alert")).toBeVisible({ timeout: 40_000 })
  await expect(notice(page)).toBeHidden()

  server.letGo()
  await page.getByRole("button", { name: "حاول مرة أخرى" }).tap()
  await expect(welcome(page)).toBeVisible()
})

test("while only Payzo's server is in trouble, the app opens and doesn't blame the internet", async ({
  page,
  server,
}) => {
  await openAndKeep(page, server.url)
  server.inTrouble = true
  await page.goto(server.url)
  await expect(page.getByRole("alert")).toBeVisible()
  await expect(notice(page)).toBeHidden()
})

test("what somebody does without internet fails at once, and is never sent later", async ({
  page,
  context,
  server,
}) => {
  await openAndKeep(page, server.url)
  await context.setOffline(true)
  await expect(notice(page)).toBeVisible()

  // No screen sends anything yet, so the test takes the app's own QueryClient out of React.
  const result = await page.evaluate(async () => {
    type Send = { mutationFn: () => Promise<unknown> }
    type Mutation = { execute: (what?: unknown) => Promise<unknown> }
    type Client = {
      getMutationCache: () => {
        build: (client: Client, send: Send) => Mutation
      }
    }
    type Part = { memoizedProps?: { client?: Client }; child?: Part }
    const [root] = Object.entries(document.getElementById("root")!)
      .filter(([name]) => name.startsWith("__reactContainer$"))
      .map(([, part]) => part as Part)
    let part = root
    while (part && !part.memoizedProps?.client) part = part.child
    const client = part!.memoizedProps!.client!
    const pay = client.getMutationCache().build(client, {
      mutationFn: () => fetch("/api/v1/a-payment", { method: "POST" }),
    })
    return Promise.race([
      pay.execute().then(
        () => "sent",
        () => "failed",
      ),
      new Promise((resolve) => setTimeout(resolve, 5_000, "waiting")),
    ])
  })
  expect(result).toBe("failed")

  await context.setOffline(false)
  await expect(notice(page)).toBeHidden()
  await expect(welcome(page)).toBeVisible()
  expect(server.asked).not.toContain("/api/v1/a-payment")
})

test.describe("on an iPhone", () => {
  test.use({ userAgent: devices["iPhone 15"].userAgent })

  test("the guide to add the app needs internet, and says so", async ({
    page,
    context,
    server,
  }) => {
    await openAndKeep(page, `${server.url}/me`)
    await context.setOffline(true)
    const add = page.getByRole("button", { name: "أضف بايزو إلى تطبيقاتك" })
    await add.tap()
    await expect(page.getByRole("alert")).toHaveText(
      "تعذّر فتح الشرح. تأكد من اتصالك بالإنترنت، ثم حاول مرة أخرى.",
    )

    await context.setOffline(false)
    await add.tap()
    await expect(page.getByRole("dialog").getByRole("listitem")).toHaveCount(3)
    await expect(page.getByRole("alert")).toBeHidden()
  })
})

test("the phone keeps the app's own files and choices, and nothing else", async ({
  page,
  server,
}) => {
  server.message = "أهلاً يا سارة 0944123456"
  await openAndKeep(page, server.url)
  await expect(page.getByText("سارة")).toBeVisible()
  // Everything a person can do so far, now that the service worker sees every request.
  await page.goto(server.url)
  await expect(page.getByText("سارة")).toBeVisible()
  for (const path of SCREENS) {
    await page.goto(`${server.url}${path}?to=0944123456`)
    await page.getByRole("heading", { level: 1 }).waitFor()
  }
  await page.goto(`${server.url}/me`)
  for (const choice of await page.getByRole("radio").all()) await choice.check()

  const kept = await page.evaluate(async () => {
    const files: Record<string, string> = {}
    for (const name of await caches.keys()) {
      const cache = await caches.open(name)
      for (const request of await cache.keys())
        files[
          request.url
            .replace(location.origin, "")
            // Workbox adds this to a name that doesn't change with its content.
            .replace(/\?__WB_REVISION__=\w+$/, "")
        ] = await (await cache.match(request))!.text()
    }
    return {
      files,
      databases: await indexedDB.databases(),
      settings: Object.entries(localStorage) as [string, string][],
      session: Object.entries(sessionStorage) as [string, string][],
      cookies: document.cookie,
    }
  })

  const addresses = Object.keys(kept.files)
  const isFile = (it: string) =>
    /^\/assets\/[\w.-]+\.(js|css|woff2|avif)$/.test(it)
  expect(addresses.filter(isFile).length).toBeGreaterThan(10)
  expect(addresses.filter((it) => !isFile(it)).sort()).toEqual([
    "/index.html",
    "/manifest.webmanifest",
  ])
  expect(JSON.stringify(kept)).not.toMatch(/سارة|944123456/)
  expect(kept.databases).toEqual([])
  expect(kept.cookies).toBe("")
  // Where the screens were scrolled to.
  expect(
    kept.session.filter(([key]) => !key.startsWith("tsr-scroll-restoration")),
  ).toEqual([])
  expect(Object.fromEntries(kept.settings)).toEqual({
    // Both are choices: see lib/preferences.ts.
    "payzo.preferences":
      '{"language":"en","digits":"arabic","theme":"dark","balance":"shown"}',
    // Somebody is signed in here, when they last used the app, and not who they are: see
    // shared/api/session.ts.
    "payzo.signed-in-here": expect.stringMatching(
      /^\{"usedAt":\d{13},"hasPasskey":false\}$/,
    ),
  })
})

test("on a first visit, the service worker waits until the screen is done", async ({
  page,
  server,
}) => {
  server.held = (path) => path.startsWith("/api/")
  await page.goto(server.url)
  // The app asks who is signed in, and then for what is on their screen.
  for (const question of ["/api/v1/session", "/api/v1/welcome"]) {
    await expect.poll(() => server.asked).toContain(question)
    await page.waitForTimeout(1_000)
    expect(server.asked).not.toContain("/sw.js")
    server.letGo()
    server.held = (path) => path === "/api/v1/welcome"
  }

  server.letGo()
  await expect(welcome(page)).toBeVisible()
  await expect.poll(() => server.asked).toContain("/sw.js")
})
