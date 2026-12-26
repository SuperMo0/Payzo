import { expect, type Page } from "@playwright/test"
import { SCREENS } from "../accessibility.ts"
import { start, newNumber, tapPin } from "../customer.ts"
import {
  openAndKeep,
  RELEASES,
  type ReleaseServer,
  test,
} from "../release-server.ts"

const offer = (page: Page) =>
  page.getByRole("status").getByText("نسخة جديدة من بايزو جاهزة")
const update = (page: Page) => page.getByRole("button", { name: "تحديث" })
const later = (page: Page) => page.getByRole("button", { name: "لاحقاً" })
const tab = (page: Page, name: string) =>
  page.getByRole("navigation").getByRole("link", { name })

/** Leaves a mark in the page. It is gone when the page loads again. */
const mark = (page: Page) => page.evaluate("window.mark = true")
const isMarked = (page: Page) => page.evaluate("window.mark === true")

/** The app has been open for a while, and the person comes back to it and unlocks it. */
async function comeBackLater(page: Page, { signedIn = true } = {}) {
  await page.clock.fastForward("16:00")
  await page.evaluate(() =>
    document.dispatchEvent(new Event("visibilitychange")),
  )
  if (!signedIn) return
  await tapPin(page)
  await expect(page.getByRole("navigation")).toBeVisible()
}

/** The releases on the phone, or nothing while another one is arriving. */
const keptReleases = async (page: Page) => {
  const names = await page.evaluate(async () => {
    const kept = await caches.keys()
    const { installing, waiting, active } =
      (await navigator.serviceWorker.getRegistration())!
    const isArriving = installing ?? waiting ?? active?.state !== "activated"
    return isArriving ? [] : kept
  })
  return names.map((name) => /-(next|third)\b/.exec(name)?.[1] ?? "first")
}

const saysNotKept = (message: { text: () => string }) =>
  message.text().includes("The app's files couldn't all be kept")

/** The phone is full: from now on, the app can't keep anything more. */
async function fillPhone(page: Page, { url }: ReleaseServer) {
  const session = await page.context().newCDPSession(page)
  await session.send("Storage.overrideQuotaForOrigin", {
    origin: url,
    quotaSize: 1,
  })
}

test("while the app stays open, a new release waits until the person wants it", async ({
  page,
  server,
}) => {
  await page.clock.install()
  await openAndKeep(page, `${server.url}/me`)
  await mark(page)

  server.release = "next"
  await comeBackLater(page)
  await expect(offer(page)).toBeVisible()
  // Nothing has changed yet, and screens not opened before still work.
  await tab(page, "الدفع").tap()
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("لمن ترسل؟")
  await tab(page, RELEASES.first).tap()

  await later(page).tap()
  await expect(offer(page)).toBeHidden()
  await comeBackLater(page)
  await expect(offer(page)).toBeVisible()
  expect(await isMarked(page)).toBe(true)

  let loads = 0
  page.on("load", () => loads++)
  await update(page).dblclick()
  await expect(tab(page, RELEASES.next)).toBeVisible()
  await expect(offer(page)).toBeHidden()
  await page.clock.fastForward("01:00")
  await expect(tab(page, RELEASES.next)).toBeVisible()
  expect(loads).toBe(1)
  await expect(page).toHaveURL(`${server.url}/me`)
})

test("opening the app brings the newest release, which isn't offered again", async ({
  page,
  server,
}) => {
  await openAndKeep(page, server.url)
  server.release = "next"
  await page.goto(`${server.url}/me`)
  await expect(tab(page, RELEASES.next)).toBeVisible()

  await expect.poll(() => keptReleases(page)).toEqual(["next"])
  await expect(offer(page)).toBeHidden()
  await tab(page, "الرئيسية").tap()
  await expect(page.getByRole("heading", { level: 1 })).not.toHaveText(
    RELEASES.next,
  )
  await expect(offer(page)).toBeHidden()

  server.reachable = false
  await page.goto(`${server.url}/activity`)
  await expect(
    page.getByRole("heading", { name: "الحركات", level: 1 }),
  ).toBeVisible()
  await expect(tab(page, RELEASES.next)).toBeVisible()
})

test("a new release brings only the files that changed", async ({
  page,
  server,
}) => {
  await openAndKeep(page, server.url)
  const before = server.asked.length
  server.release = "next"
  await page.reload()
  await expect.poll(() => keptReleases(page)).toEqual(["next"])

  const files = server.asked
    .slice(before)
    .filter((path) => /^\/assets\/.+\.(js|css|woff2)$/.test(path))
    // The phone doesn't keep this one: see vite/pwa.ts.
    .filter((path) => !path.startsWith("/assets/telemetry-"))
  expect(files).not.toEqual([])
  expect(files.filter((path) => !path.includes("-next."))).toEqual([])
})

test("a release that breaks as it starts is gone with the first reload after its repair", async ({
  page,
  server,
}) => {
  await page.clock.install()
  await openAndKeep(page, `${server.url}/me`)
  server.release = "next"
  server.broken = "next"
  await comeBackLater(page)
  const problem = page.waitForEvent("pageerror")
  await update(page).tap()
  expect((await problem).message).toBe("a broken release")
  await expect(page.getByRole("navigation")).toBeHidden()

  server.release = "third"
  await page.reload()
  await expect(tab(page, RELEASES.third)).toBeVisible()
})

test("a phone without room for a new release gets it all the same", async ({
  page,
  server,
}) => {
  await openAndKeep(page, server.url)
  await fillPhone(page, server)

  server.release = "next"
  const notKept = page.waitForEvent("console", saysNotKept)
  await page.reload()
  await expect(tab(page, RELEASES.next)).toBeVisible()

  // Without internet, the app opens in the release that was kept before.
  await notKept
  await expect.poll(() => keptReleases(page)).toEqual(["first"])
  server.reachable = false
  await page.reload()
  await expect(tab(page, RELEASES.first)).toBeVisible()
})

test("a release's files stay while a tab shows it, and no longer", async ({
  page,
  context,
  server,
}) => {
  await openAndKeep(page, server.url)
  const other = await context.newPage()
  await other.goto(`${server.url}/me`)
  await other.getByRole("heading", { level: 1 }).waitFor()
  await mark(other)

  for (const release of ["next", "third"] as const) {
    server.release = release
    await page.reload()
    await expect(tab(page, RELEASES[release])).toBeVisible()
    await expect.poll(() => keptReleases(page)).toEqual(["first", release])
  }

  // The other tab opens a screen it never opened before. Its file is gone from the server.
  await expect(offer(other)).toBeVisible()
  await tab(other, "الحركات").tap()
  await expect(
    other.getByRole("heading", { name: "الحركات", level: 1 }),
  ).toBeVisible()
  expect(await isMarked(other)).toBe(true)

  await tab(other, RELEASES.first).tap()
  await update(other).tap()
  await expect(tab(other, RELEASES.third)).toBeVisible()
  await expect(offer(other)).toBeHidden()
  server.release = "next"
  await page.reload()
  await expect.poll(() => keptReleases(page)).toEqual(["third", "next"])
})

test("a tab that still waits for its data gets the offer too", async ({
  page,
  context,
  server,
}) => {
  await openAndKeep(page, server.url)
  // Two answers and not all: while a page waits for three or more, Chrome puts off looking for a new release. So with three
  // slow answers the offer comes later, and still comes.
  server.held = (path) => /\/(welcome|session)$/.test(path)
  await page.reload()
  await expect(tab(page, RELEASES.first)).toBeVisible()

  server.release = "next"
  const other = await context.newPage()
  await other.goto(`${server.url}/activity`)
  await expect.poll(() => keptReleases(other)).toContain("next")

  server.letGo()
  await expect(offer(page)).toBeVisible()
})

test("a release that is only half there isn't offered, and the old one goes on", async ({
  page,
  server,
}) => {
  await page.clock.install()
  await openAndKeep(page, `${server.url}/me`)
  server.release = "next"
  server.halfway = true
  const failed = page.waitForEvent("console", saysNotKept)
  await comeBackLater(page)
  await failed
  await expect(offer(page)).toBeHidden()
  await expect.poll(() => keptReleases(page)).toEqual(["first"])

  server.reachable = false
  await page.goto(`${server.url}/pay`)
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("لمن ترسل؟")

  // Once the release is complete, the next opening finds it.
  server.reachable = true
  server.halfway = false
  await page.goto(server.url)
  await expect(tab(page, RELEASES.next)).toBeVisible()
  await expect.poll(() => keptReleases(page)).toEqual(["next"])
})

test("files that couldn't be kept are recorded once", async ({
  page,
  server,
}) => {
  await fillPhone(page, server)
  let recorded = 0
  page.on("console", (message) => {
    if (saysNotKept(message)) recorded++
  })
  const notKept = page.waitForEvent("console", saysNotKept)
  await page.goto(server.url)
  await notKept
  // Whatever the page said until now has arrived, too.
  expect(await page.evaluate(() => caches.keys())).toEqual([])
  expect(recorded).toBe(1)
})

test("when the browser can't read what it has kept, the app comes from the server", async ({
  page,
  server,
}) => {
  server.aroundWorker = `addEventListener("activate", () => {
    for (const name of ["open", "match", "keys"])
      CacheStorage.prototype[name] = () => Promise.reject(new Error("no storage"))
  });`
  await openAndKeep(page, server.url)

  await page.goto(`${server.url}/pay`)
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("لمن ترسل؟")
})

test("the server can send somebody on to another screen", async ({
  page,
  server,
}) => {
  await openAndKeep(page, server.url)
  server.sendsOn = { "/back-from-the-bank": "/activity" }
  await page.goto(`${server.url}/back-from-the-bank`)
  await expect(page).toHaveURL(`${server.url}/activity`)
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("الحركات")
})

test("the offer moves nothing, and shows only where nobody types", async ({
  page,
  server,
}) => {
  await page.clock.install()
  await openAndKeep(page, server.url)
  const release = { "/": "next", "/me": "third" } as const
  /** Where everything is that a finger could be about to tap, and the headings between. */
  const places = () =>
    page.locator("a, button, input, h1, h2").evaluateAll((elements) =>
      elements.map((element) => {
        const { x, y, width, height } = element.getBoundingClientRect()
        const top = document.elementFromPoint(x + width / 2, y + height / 2)
        return { x, y, covered: !element.contains(top) }
      }),
    )

  // It arrives while the person looks at the screen.
  for (const path of ["/", "/me"] as const) {
    await page.goto(server.url + path)
    await page.getByRole("heading", { level: 1 }).waitFor()
    const before = await places()
    server.release = release[path]
    await comeBackLater(page)
    await expect(offer(page)).toBeVisible()
    expect(await places()).toEqual(expect.arrayContaining(before))
  }

  // It is still there on every other screen, but a screen that doesn't ask for it doesn't show it.
  const shown: string[] = []
  for (const path of SCREENS) {
    await page.evaluate((path) => {
      history.pushState({}, "", path)
    }, path)
    await expect(page).toHaveURL(server.url + path)
    await page.getByRole("heading", { level: 1 }).waitFor()
    await page.waitForFunction(
      (path) => document.title && location.pathname === path,
      path,
    )
    if (await offer(page).isVisible()) shown.push(path)
  }
  expect(shown).toEqual(["/", "/me"])
})

test("nobody gets the offer while they sign in, and the steps go on in the old release", async ({
  page,
  server,
}) => {
  await page.clock.install()
  await page.context().clearCookies()
  await openAndKeep(page, server.url)
  await start(page)
  // Its steps aren't kept on the phone, so they come along with the first one.
  await expect
    .poll(() => server.asked.some((path) => path.startsWith("/assets/code-")))
    .toBe(true)
  await mark(page)
  server.release = "next"
  await comeBackLater(page, { signedIn: false })
  await expect.poll(() => keptReleases(page)).toEqual(["first", "next"])
  await expect(offer(page)).toBeHidden()

  await page.getByLabel("رقم الهاتف").fill(newNumber())
  await page.getByRole("button", { name: "أرسل الرمز" }).tap()
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("اكتب الرمز")
  await expect(offer(page)).toBeHidden()
  expect(await isMarked(page)).toBe(true)
})

test.describe("in a browser without a service worker", () => {
  test.use({ serviceWorkers: "block" })

  const problem = (page: Page) =>
    page.getByRole("heading", { name: "تعذّر فتح هذه الصفحة" })
  const loadAgain = (page: Page) =>
    page.getByRole("button", { name: "إعادة التحميل" })

  const openAndMark = async (page: Page, server: ReleaseServer) => {
    await page.goto(server.url)
    await page.getByRole("heading", { level: 1 }).waitFor()
    await mark(page)
  }

  test("a screen whose file is gone offers to load the app again", async ({
    page,
    server,
  }) => {
    await openAndMark(page, server)
    server.release = "next"

    await tab(page, "الدفع").tap()
    await expect(problem(page)).toBeVisible()
    expect(await isMarked(page)).toBe(true) // not without asking

    await loadAgain(page).tap()
    await expect(tab(page, RELEASES.next)).toBeVisible()
    await expect(page.getByRole("heading", { level: 1 })).toHaveText(
      "لمن ترسل؟",
    )
  })

  test("without internet, loading again never leaves the person without the app", async ({
    page,
    server,
  }) => {
    await openAndMark(page, server)
    server.reachable = false

    await tab(page, "الدفع").tap()
    await expect(problem(page)).toBeVisible()
    await loadAgain(page).tap()
    await expect(
      page.getByRole("status").getByText("أنت غير متصل بالإنترنت"),
    ).toBeVisible()
    await expect(loadAgain(page)).toBeEnabled()
    expect(await isMarked(page)).toBe(true)

    server.reachable = true
    await loadAgain(page).tap()
    await expect(page.getByRole("heading", { level: 1 })).toHaveText(
      "لمن ترسل؟",
    )
  })
})
