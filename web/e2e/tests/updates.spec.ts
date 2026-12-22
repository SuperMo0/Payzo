import { expect, type Page } from "@playwright/test"
import {
  NEW_NAME,
  OLD_NAME,
  openAndKeep,
  type ReleaseServer,
  test,
} from "../release-server.ts"

const offer = (page: Page) =>
  page.getByRole("status").getByText("نسخة جديدة من بايزو جاهزة")
const update = (page: Page) => page.getByRole("button", { name: "تحديث" })
const tab = (page: Page, name: string) =>
  page.getByRole("navigation").getByRole("link", { name })

/** Leaves a mark in the page. It is gone when the page loads again. */
const mark = (page: Page) => page.evaluate("window.mark = true")
const isMarked = (page: Page) => page.evaluate("window.mark === true")

/** The app has been open for a while, and the person comes back to it. */
async function comeBackLater(page: Page) {
  await page.clock.fastForward("16:00")
  await page.evaluate(() =>
    document.dispatchEvent(new Event("visibilitychange")),
  )
}

test("a new release waits until the person wants it", async ({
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
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("الدفع")
  await expect(tab(page, OLD_NAME)).toBeVisible()
  expect(await isMarked(page)).toBe(true)

  await page.getByRole("button", { name: "لاحقاً" }).tap()
  await expect(offer(page)).toBeHidden()
  await page.reload()
  await expect(offer(page)).toBeVisible()
  await expect(tab(page, OLD_NAME)).toBeVisible()

  let loads = 0
  page.on("load", () => loads++)
  await update(page).dblclick()
  await expect(tab(page, NEW_NAME)).toBeVisible()
  await expect(offer(page)).toBeHidden()
  await page.clock.fastForward("01:00")
  await expect(tab(page, NEW_NAME)).toBeVisible()
  expect(loads).toBe(1)
  await expect(page).toHaveURL(`${server.url}/pay`)
})

test("an update in one tab leaves the other tab alone, which can follow", async ({
  page,
  context,
  server,
}) => {
  await openAndKeep(page, server.url)
  const other = await context.newPage()
  await other.goto(`${server.url}/pay`)
  await mark(other)

  server.release = "next"
  await page.reload()
  await update(page).tap()
  await expect(tab(page, NEW_NAME)).toBeVisible()

  // The other tab opens a screen it never opened before. Its file is gone from the server.
  await expect(offer(other)).toBeVisible()
  await tab(other, "الحركات").tap()
  await expect(
    other.getByRole("heading", { name: "الحركات", level: 1 }),
  ).toBeVisible()
  expect(await isMarked(other)).toBe(true)

  await update(other).tap()
  await expect(tab(other, NEW_NAME)).toBeVisible()
  await expect(offer(other)).toBeHidden()
})

test("after an update, the app opens without internet in its new release", async ({
  page,
  server,
}) => {
  await openAndKeep(page, server.url)
  server.release = "next"
  await page.reload()
  await update(page).tap()
  await expect(tab(page, NEW_NAME)).toBeVisible()

  server.reachable = false
  await page.goto(`${server.url}/activity`)
  await expect(
    page.getByRole("heading", { name: "الحركات", level: 1 }),
  ).toBeVisible()
  await expect(tab(page, NEW_NAME)).toBeVisible()
})

test("a release that is only half there isn't offered, and the old one goes on", async ({
  page,
  server,
}) => {
  await openAndKeep(page, server.url)
  server.release = "halfway"
  const before = server.asked.length
  await page.reload()
  await expect
    .poll(() => server.asked.slice(before))
    .toEqual(expect.arrayContaining(["/sw.js", "/"]))
  await page.waitForTimeout(1_000)
  await expect(offer(page)).toBeHidden()

  server.reachable = false
  await page.goto(`${server.url}/pay`)
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("الدفع")

  // Once the release is complete, the next opening finds it.
  server.reachable = true
  server.release = "next"
  await page.reload()
  await expect(offer(page)).toBeVisible()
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
    await expect(tab(page, NEW_NAME)).toBeVisible()
    await expect(page.getByRole("heading", { level: 1 })).toHaveText("الدفع")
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
    await expect(page.getByRole("status")).toContainText(
      "أنت غير متصل بالإنترنت",
    )
    await expect(loadAgain(page)).toBeEnabled()
    expect(await isMarked(page)).toBe(true)

    server.reachable = true
    await loadAgain(page).tap()
    await expect(page.getByRole("heading", { level: 1 })).toHaveText("الدفع")
  })
})
