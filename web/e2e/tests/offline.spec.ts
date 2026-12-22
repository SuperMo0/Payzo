import { expect, type Page } from "@playwright/test"
import { openAndKeep, test } from "../release-server.ts"

const OFFLINE = "أنت غير متصل بالإنترنت"
const notice = (page: Page) => page.getByRole("status").getByText(OFFLINE)
const welcome = (page: Page) =>
  page.getByRole("heading", { name: "أهلاً بك في بايزو" })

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
  await expect(
    page.getByRole("heading", { name: "تعذّر الاتصال ببايزو الآن" }),
  ).toBeVisible()
  await expect(notice(page)).toBeVisible()

  await context.setOffline(false)
  await expect(welcome(page)).toBeVisible()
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

  // The words of the other language and the guide are files of their own.
  await page.goto(`${server.url}/me`)
  await page.getByRole("radio", { name: "English" }).check()
  await expect(page.getByRole("status")).toContainText("You’re offline")
})

test("Wi-Fi that leads nowhere counts as no internet, whatever the phone says", async ({
  page,
  server,
}) => {
  await openAndKeep(page, `${server.url}/activity`)

  // Home asks the server for something, and hears nothing.
  server.reachable = false
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await expect(notice(page)).toBeVisible()
  expect(await page.evaluate("navigator.onLine")).toBe(true)

  server.reachable = true
  await expect(notice(page)).toBeHidden({ timeout: 10_000 })
  await expect(welcome(page)).toBeVisible()

  // This screen asks for nothing, so the app has to find out by itself, both times.
  server.reachable = false
  await page.goto(`${server.url}/activity`)
  await expect(notice(page)).toBeVisible()
  server.reachable = true
  await expect(notice(page)).toBeHidden({ timeout: 10_000 })
})

test("a slow connection isn't called offline", async ({ page, server }) => {
  await openAndKeep(page, server.url)

  server.held = () => true
  await page.goto(server.url)
  // The app stops waiting for the answer, and offers to try again.
  await expect(page.getByRole("alert")).toBeVisible({ timeout: 15_000 })
  await expect(notice(page)).toBeHidden()

  server.letGo()
  await page.getByRole("button", { name: "حاول مرة أخرى" }).tap()
  await expect(welcome(page)).toBeVisible()
})

test("when only Payzo's server is down, the app doesn't blame the internet", async ({
  page,
  server,
}) => {
  await page.route("**/api/v1/welcome", (route) =>
    route.fulfill({ status: 503, body: "" }),
  )
  await page.goto(server.url)
  await expect(page.getByRole("alert")).toBeVisible()
  await expect(notice(page)).toBeHidden()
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
  for (const path of ["/pay?to=0944123456", "/scan", "/activity", "/me"]) {
    await page.goto(server.url + path)
    await page.getByRole("heading", { level: 1 }).waitFor()
  }
  for (const choice of await page.getByRole("radio").all()) await choice.check()

  const kept = await page.evaluate(async () => {
    const files: Record<string, string> = {}
    for (const name of await caches.keys()) {
      const cache = await caches.open(name)
      for (const request of await cache.keys())
        files[request.url.replace(location.origin, "")] =
          await (await cache.match(request))!.text()
    }
    return {
      files,
      databases: await indexedDB.databases(),
      settings: Object.entries(localStorage) as [string, string][],
      session: Object.keys(sessionStorage),
      cookies: document.cookie,
    }
  })

  const addresses = Object.keys(kept.files)
  expect(addresses).toContain("/")
  expect(addresses.length).toBeGreaterThan(10)
  expect(addresses.filter((it) => it !== "/")).toEqual(
    addresses.filter((it) => /^\/assets\/[\w-]+\.(js|css|woff2)$/.test(it)),
  )
  expect(JSON.stringify(kept)).not.toMatch(/سارة|944123456/)
  expect(kept.databases).toEqual([])
  expect(kept.cookies).toBe("")
  // Where the screens were scrolled to.
  expect(
    kept.session.filter((key) => !key.startsWith("tsr-scroll-restoration")),
  ).toEqual([])
  // Both are choices: see lib/preferences.ts.
  expect(kept.settings).toEqual([
    ["payzo.preferences", '{"language":"en","digits":"arabic","theme":"dark"}'],
  ])
})

test("on a first visit, the service worker waits until the screen is done", async ({
  page,
  server,
}) => {
  server.held = (path) => path.startsWith("/api/")
  await page.goto(server.url)
  await expect.poll(() => server.asked).toContain("/api/v1/welcome")
  await page.waitForTimeout(1_000)
  expect(server.asked).not.toContain("/sw.js")

  server.letGo()
  await expect(welcome(page)).toBeVisible()
  await expect.poll(() => server.asked).toContain("/sw.js")
})
