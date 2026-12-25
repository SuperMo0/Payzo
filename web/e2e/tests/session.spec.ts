import {
  type BrowserContext,
  type Cookie,
  expect,
  mergeTests,
  type Page,
} from "@playwright/test"
import { SCREENS } from "../accessibility.ts"
import {
  FIRST_SCREEN,
  lockOnServer,
  signUpOnScreen,
  tapPin,
  test as withCustomer,
} from "../customer.ts"
import {
  choosePerson,
  tapKeys,
  test as withOther,
  withBank,
} from "../paying.ts"

const test = mergeTests(withCustomer, withOther)

const ME = "**/api/v1/me"
const SESSION = "**/api/v1/session"
const title = (page: Page) => page.getByRole("heading", { level: 1 })
const myNumber = (page: Page) => page.getByRole("img", { name: "رقم ينتهي" })
/** What the screen itself says. The line about the connection is below it. */
const status = (page: Page) => page.getByRole("main").getByRole("status")
const HOME = "أهلاً بك في بايزو"
const SIGN_IN = "ما رقم هاتفك؟"

/** The cookie that keeps a person signed in. */
const sessionCookie = async (context: BrowserContext) =>
  (await context.cookies()).find(
    (it) => it.name === "__Host-Http-payzo-session",
  )!

/** For a request from somewhere else that has a copy of this cookie. */
const withCopyOf = ({ name, value }: Cookie) => ({
  headers: { cookie: `${name}=${value}` },
})

const toMe = (page: Page) => page.getByRole("link", { name: "ملفي" }).tap()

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
    await expect(title(page)).toHaveText(FIRST_SCREEN)
    await expect(page).toHaveURL("/welcome")
    await expect(page.getByRole("navigation")).toBeHidden()
  }
})

test("somebody who is signed in has no use for the first screen or the sign-in", async ({
  page,
}) => {
  for (const path of ["/welcome", "/sign-in"]) {
    await page.goto(path)

    await expect(title(page)).toHaveText(HOME)
    await expect(page).toHaveURL("/")
  }
})

test("no script can read what keeps a person signed in", async ({ page }) => {
  await page.goto("/me")
  await expect(myNumber(page)).toBeVisible()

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
  expect(readable).not.toContain(cookie.value)
  expect(cookie).toMatchObject({
    httpOnly: true,
    secure: true,
    sameSite: "Strict",
    path: "/",
  })
})

test("whoever has been here before sees the app at once, and nothing about them until the server has answered", async ({
  page,
}) => {
  await page.goto("/me")
  await expect(myNumber(page)).toBeVisible()
  let answer = () => {}
  const wait = new Promise<void>((resolve) => (answer = resolve))
  await page.route("**/api/v1/**", async (route) => {
    await wait
    await route.continue()
  })

  await page.goto("/me")

  await expect(page.getByRole("navigation")).toBeVisible()
  await expect(page.getByRole("heading", { name: "رقم هاتفك" })).toBeVisible()
  await expect(myNumber(page)).toBeHidden()
  answer()
  await expect(myNumber(page)).toBeVisible()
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

test("a person whose connection breaks while the app opens stays signed in", async ({
  page,
}) => {
  await page.route(
    SESSION,
    async (route) => {
      await route.fetch()
      await route.abort()
    },
    { times: 1 },
  )

  await page.goto("/")
  await expect(title(page)).toHaveText("تعذّر الاتصال ببايزو الآن")
  await page.getByRole("button", { name: "حاول مرة أخرى" }).tap()

  await expect(title(page)).toHaveText(HOME)
  await expect(page.getByRole("main")).toBeFocused()

  // The phone now remembers that somebody is signed in, so the app opens without this answer.
  await page.route(SESSION, (route) => route.abort())
  await page.goto("/")
  await expect(title(page)).toHaveText(HOME)
  await toMe(page)
  await expect(myNumber(page)).toBeVisible()
})

for (const [when, next] of [
  ["while the app is open", (page) => toMe(page)],
  ["while the app is closed", (page) => page.goto("/")],
] as [string, (page: Page) => Promise<unknown>][]) {
  test(`whoever was signed out from somewhere else ${when} is told`, async ({
    page,
    context,
    request,
  }) => {
    await page.goto("/")
    await expect(title(page)).toHaveText(HOME)
    // The app also asks something by itself after its first screen, and would hear of it then.
    await page.waitForLoadState("networkidle")
    const cookie = await sessionCookie(context)
    await request.delete("/api/v1/session", withCopyOf(cookie))

    await next(page)

    await expect(title(page)).toHaveText(SIGN_IN)
    await expect(status(page)).toHaveText(
      "لحماية حسابك، عليك تسجيل الدخول من جديد.",
    )
    // Once is enough.
    await page.goto("/")
    await expect(title(page)).toHaveText(FIRST_SCREEN)
    await expect(status(page)).toBeHidden()
  })
}

test("whoever comes back after Safari cleared what the app keeps is still signed in", async ({
  page,
}) => {
  await page.goto("/")
  await expect(title(page)).toHaveText(HOME)
  // It does that after a week without a visit, and leaves cookies that a server has set.
  await page.evaluate(() => {
    localStorage.clear()
  })

  await page.reload()

  await expect(title(page)).toHaveText(HOME)
})

test("an app on the home screen has a sign-in of its own, and Safari keeps its own", async ({
  page,
  context,
  browser,
}) => {
  // An iPhone gives a new app a copy of Safari's cookies, and nothing else that Safari keeps.
  const { cookies } = await context.storageState()
  const phone = await browser.newContext({
    storageState: { cookies, origins: [] },
  })
  // How an iPhone tells the installed app apart from Safari.
  await phone.addInitScript(() => {
    Object.defineProperty(navigator, "standalone", { value: true })
  })
  const app = await phone.newPage()
  expect((await sessionCookie(phone)).value).toBe(
    (await sessionCookie(context)).value,
  )

  await app.goto("/")
  await expect(title(app)).toHaveText(FIRST_SCREEN)
  await signUpOnScreen(app)
  await app.reload()
  await expect(title(app)).toHaveText(HOME)

  // Signing out of one leaves the other alone.
  await toMe(app)
  await signOut(app)
  await expect(title(app)).toHaveText(FIRST_SCREEN)
  await page.goto("/")
  await expect(title(page)).toHaveText(HOME)
  await phone.close()
})

test("signing out ends the session in every tab and on the server", async ({
  page,
  context,
  request,
}) => {
  await page.goto("/")
  await toMe(page)
  const cookie = await sessionCookie(context)
  expect((await request.get("/api/v1/me", withCopyOf(cookie))).ok()).toBe(true)
  const second = await context.newPage()
  await second.goto("/activity")
  await expect(second.getByRole("navigation")).toBeVisible()
  await page.bringToFront()

  await signOut(page)

  await expect(title(page)).toHaveText(FIRST_SCREEN)
  await expect(title(second)).toHaveText(FIRST_SCREEN)
  expect(await sessionCookie(context)).toBeUndefined()
  const me = await request.get("/api/v1/me", withCopyOf(cookie))
  expect(me.status()).toBe(401)
  await page.goBack()
  await expect(title(page)).toHaveText(FIRST_SCREEN)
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
  await toMe(page)
  await expect(myNumber(page)).toBeVisible()
  await signOut(page)
  await expect(title(page)).toHaveText(FIRST_SCREEN)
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
  await expect(title(second)).toHaveText(FIRST_SCREEN)

  // This tab gets its answer about the new one late.
  let answer = () => {}
  const wait = new Promise<void>((resolve) => (answer = resolve))
  await page.route(ME, async (route) => {
    await wait
    await route.continue()
  })
  const phone = await signUpOnScreen(second)
  await page.bringToFront()
  await expect(page.getByRole("navigation")).toBeVisible()
  await toMe(page)

  // Until the answer is there, nothing is shown, and not what was known before.
  await expect(page.getByRole("heading", { name: "رقم هاتفك" })).toBeVisible()
  await expect(myNumber(page)).toBeHidden()
  answer()
  await expect(myNumber(page)).toHaveAccessibleName(
    `رقم ينتهي بـ ${phone.slice(-3)}`,
  )
})

test("what somebody was about to pay is gone when the next person signs in, and stays when they only unlock another tab", async ({
  page,
  context,
  other,
}) => {
  const me = await withBank(page)
  await choosePerson(page, other)
  await tapKeys(page, "1250")
  const amount = page.getByRole("main").locator("output")
  const second = await context.newPage()
  await second.goto("/me")
  await expect(myNumber(second)).toBeVisible()

  // The same person unlocks the other tab.
  lockOnServer(me.number)
  await second.reload()
  await second.getByText("لفتح بايزو").waitFor()
  await tapPin(second)
  await expect(myNumber(second)).toBeVisible()
  await page.bringToFront()
  await expect(amount).toContainText("1,250")
  await expect(title(page)).toContainText(other.name)

  // A tab in the background sleeps. When it asks who is signed in, somebody else is.
  let answer = () => {}
  const wait = new Promise<void>((resolve) => (answer = resolve))
  await page.route(SESSION, async (route) => {
    await wait
    await route.continue()
  })
  await second.bringToFront()
  await signOut(second)
  await signUpOnScreen(second)
  answer()
  await page.bringToFront()

  await expect(page.getByText(other.name)).toHaveCount(0)
  await expect(page.getByText("1,250")).toHaveCount(0)
  await expect(page).toHaveURL("/pay")
})

test("when the number can't be fetched, the rest of Me still works", async ({
  page,
}) => {
  await page.route(ME, (route) => route.abort())
  await page.goto("/")
  await expect(title(page)).toHaveText(HOME)
  await toMe(page)
  await expect(
    page.getByRole("heading", { name: "تعذّر الاتصال ببايزو الآن" }),
  ).toBeVisible()
  await expect(page.getByLabel("English")).toBeEnabled()

  await page.unroute(ME)
  await page.getByRole("button", { name: "حاول مرة أخرى" }).tap()
  await expect(myNumber(page)).toBeVisible()
})
