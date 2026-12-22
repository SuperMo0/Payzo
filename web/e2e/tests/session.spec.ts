import { type BrowserContext, expect, type Page } from "@playwright/test"
import { SCREENS } from "../accessibility.ts"
import { signUpOnScreen, test } from "../customer.ts"

const SESSION = "**/api/v1/session"
const title = (page: Page) => page.getByRole("heading", { level: 1 })
const myNumber = (page: Page) => page.getByRole("img", { name: "رقم ينتهي" })
const HOME = "أهلاً بك في بايزو"
const SIGN_IN = "ما رقم هاتفك؟"

/** The cookie that keeps a person signed in. No script of ours, or of anybody else, can read it. */
const sessionCookie = async (context: BrowserContext) =>
  (await context.cookies()).find((it) => it.name === "__Host-payzo-session")!

async function signOut(page: Page) {
  await page.getByRole("button", { name: "تسجيل الخروج" }).tap()
  await page
    .getByRole("alertdialog")
    .getByRole("button", { name: "تسجيل الخروج" })
    .tap()
  await expect(page.getByRole("alertdialog")).toBeHidden()
}

test("nobody sees a screen of the app without signing in", async ({ page }) => {
  await page.context().clearCookies()

  for (const path of SCREENS) {
    await page.goto(path)
    await expect(title(page)).toHaveText(SIGN_IN)
    await expect(page).toHaveURL("/sign-in")
    await expect(page.getByRole("navigation")).toBeHidden()
  }
})

test("somebody who is signed in has no use for the sign-in", async ({
  page,
}) => {
  await page.goto("/sign-in")

  await expect(title(page)).toHaveText(HOME)
  await expect(page).toHaveURL("/")
})

test("neither token is kept where a script finds it", async ({ page }) => {
  const renewed = page.waitForResponse(SESSION)
  await page.goto("/me")
  await expect(myNumber(page)).toBeVisible()
  const { session } = (await (await renewed).json()) as {
    session: { accessToken: string }
  }

  const readable = await page.evaluate(async () =>
    JSON.stringify([
      Object.entries(localStorage),
      Object.entries(sessionStorage),
      document.cookie,
      history.state,
      location.href,
      await indexedDB.databases(),
      await caches.keys(),
      Object.values(window).filter((value) => typeof value === "string"),
    ]),
  )
  const cookie = await sessionCookie(page.context())
  expect(readable).not.toContain(session.accessToken)
  expect(readable).not.toContain(cookie.value)
  expect(cookie).toMatchObject({
    httpOnly: true,
    secure: true,
    sameSite: "Strict",
    path: "/",
  })
})

test("access that is over is renewed without anybody noticing", async ({
  page,
}) => {
  await page.clock.install()
  await page.goto("/")
  await expect(title(page)).toHaveText(HOME)
  const before = await sessionCookie(page.context())

  await page.clock.fastForward("05:00")
  await page.getByRole("link", { name: "ملفي" }).tap()

  await expect(myNumber(page)).toBeVisible()
  expect((await sessionCookie(page.context())).value).not.toBe(before.value)
})

test("two tabs that open at the same moment both stay signed in", async ({
  page,
  context,
}) => {
  const tabs = [page, await context.newPage(), await context.newPage()]

  for (let round = 0; round < 3; round++) {
    await Promise.all(tabs.map((tab) => tab.goto("/me")))
    for (const tab of tabs) await expect(myNumber(tab)).toBeVisible()
  }
})

test("a person whose connection breaks at the wrong moment stays signed in", async ({
  page,
  context,
}) => {
  const before = await sessionCookie(context)
  // The server hands out a new token, but it never arrives: the phone still has the old one.
  await page.route(
    SESSION,
    async (route) => {
      await route.fetch()
      await context.addCookies([before])
      await route.abort()
    },
    { times: 1 },
  )

  await page.goto("/")
  await expect(title(page)).toHaveText("تعذّر الاتصال ببايزو الآن")
  await page.getByRole("button", { name: "حاول مرة أخرى" }).tap()

  await expect(title(page)).toHaveText(HOME)
  await expect(page.getByRole("main")).toBeFocused()
})

test("when a stolen token is used, both sides are signed out, and the person is told", async ({
  page,
  context,
  playwright,
  baseURL,
}) => {
  test.slow() // the server forgives a late answer for a quarter of a minute
  const stolen = await sessionCookie(context)
  for (const path of ["/", "/me"]) {
    await page.goto(path)
    await expect(page.getByRole("navigation")).toBeVisible()
  }
  await page.waitForTimeout(16_000)

  const thief = await playwright.request.newContext({ baseURL })
  const answer = await thief.post("/api/v1/session", {
    headers: { cookie: `${stolen.name}=${stolen.value}` },
  })
  expect(answer.status()).toBe(401)
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await page.getByRole("link", { name: "ملفي" }).tap()

  await expect(title(page)).toHaveText(SIGN_IN)
  await expect(page.getByRole("status")).toHaveText(
    "لحماية حسابك، عليك تسجيل الدخول من جديد.",
  )
})

test("an app on the home screen has a sign-in of its own, and Safari keeps its own", async ({
  page,
  context,
  browser,
}) => {
  // An iPhone gives a new app a copy of Safari's cookies, and nothing else that Safari keeps. If both
  // used the same token, the server would take one of them for a thief.
  const { cookies } = await context.storageState()
  const phone = await browser.newContext({
    storageState: { cookies, origins: [] },
  })
  // How an iPhone tells the installed app apart from Safari.
  await phone.addInitScript(() => {
    Object.defineProperty(navigator, "standalone", { value: true })
  })
  const app = await phone.newPage()

  await app.goto("/")
  await expect(title(app)).toHaveText(SIGN_IN)
  await signUpOnScreen(app)
  await app.reload()
  await expect(title(app)).toHaveText(HOME)

  await page.goto("/")
  await expect(title(page)).toHaveText(HOME)
  expect((await sessionCookie(phone)).value.split(".")[1]).not.toBe(
    (await sessionCookie(context)).value.split(".")[1],
  )
  await phone.close()
})

test("signing out ends the session in every tab and on the server", async ({
  page,
  context,
  request,
}) => {
  const renewed = page.waitForResponse(SESSION)
  await page.goto("/")
  await page.getByRole("link", { name: "ملفي" }).tap()
  const { session } = (await (await renewed).json()) as {
    session: { accessToken: string }
  }
  const second = await context.newPage()
  await second.goto("/activity")
  await expect(second.getByRole("navigation")).toBeVisible()
  await page.bringToFront()

  await signOut(page)

  await expect(title(page)).toHaveText(SIGN_IN)
  await expect(title(second)).toHaveText(SIGN_IN)
  expect(await sessionCookie(context)).toBeUndefined()
  const me = await request.get("/api/v1/me", {
    headers: { authorization: `Bearer ${session.accessToken}` },
  })
  expect(me.status()).toBe(401)
  await page.goBack()
  await expect(title(page)).toHaveText(SIGN_IN)
})

test("when signing out fails, the person stays signed in and can try again", async ({
  page,
}) => {
  await page.goto("/me")
  await expect(myNumber(page)).toBeVisible()
  await page.context().setOffline(true)

  await signOut(page)

  await expect(page.getByRole("alert")).toHaveText(
    "لم تخرج من حسابك بعد. تأكد من اتصالك بالإنترنت، ثم حاول مرة أخرى.",
  )
  await page.context().setOffline(false)
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await expect(title(page)).toHaveText(HOME)
  await page.getByRole("link", { name: "ملفي" }).tap()
  await expect(myNumber(page)).toBeVisible()
  await signOut(page)
  await expect(title(page)).toHaveText(SIGN_IN)
})

test("a tab never shows one customer's data to another", async ({
  page,
  context,
}) => {
  await page.goto("/me")
  await expect(myNumber(page)).toBeVisible()
  const second = await context.newPage()
  await second.goto("/me")
  await signOut(second)
  await expect(title(second)).toHaveText(SIGN_IN)

  const phone = await signUpOnScreen(second)
  await page.bringToFront()
  let answer = () => {}
  const wait = new Promise<void>((resolve) => (answer = resolve))
  await page.route("**/api/v1/me", async (route) => {
    await wait
    await route.continue()
  })
  await page.getByRole("link", { name: "ملفي" }).tap()

  // Until the answer is there, nothing is shown, and not what was known before.
  await expect(page.getByRole("heading", { name: "رقم هاتفك" })).toBeVisible()
  await expect(myNumber(page)).toBeHidden()
  answer()
  await expect(myNumber(page)).toHaveAccessibleName(
    `رقم ينتهي بـ ${phone.slice(-3)}`,
  )
})

test("when the number can't be fetched, the rest of Me still works", async ({
  page,
}) => {
  await page.route("**/api/v1/me", (route) => route.abort())
  await page.goto("/me")
  await expect(
    page.getByRole("heading", { name: "تعذّر الاتصال ببايزو الآن" }),
  ).toBeVisible()
  await expect(page.getByLabel("English")).toBeEnabled()

  await page.unroute("**/api/v1/me")
  await page.getByRole("button", { name: "حاول مرة أخرى" }).tap()
  await expect(myNumber(page)).toBeVisible()
})
