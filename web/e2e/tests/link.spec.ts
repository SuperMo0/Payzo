import { expect, type Page, type Request } from "@playwright/test"
import {
  expectAccessible,
  expectFits,
  expectFocusInSight,
  LOOKS,
} from "../accessibility.ts"
import {
  atTheBank,
  goToBank,
  linkOnScreen,
  lockOnServer,
  signUp,
  tapPin,
  test,
} from "../customer.ts"
import { compose } from "../stack.ts"

const title = (page: Page) => page.getByRole("heading", { level: 1 })
const ANSWER = "**/api/v1/bank-links/answer"
const BACK = "/bank-link/test-banks?code=a-code&state=a-state&iss=a-bank"

const UNSURE = "لم نعرف كيف انتهى الربط."

/** Every reason the server gives, and what the button then offers. */
const REFUSALS = {
  "link-cancelled": ["لم تربط حسابك", "اختر البنك", "/link"],
  "link-over": ["انتهى هذا الربط", "ابدأ من جديد", "/link"],
  "link-refused": ["لم يقبل البنك الربط", "حاول مرة أخرى", "/link"],
  "other-phone": ["رقم هاتفك مختلف في البنك", "اختر بنكاً آخر", "/link"],
  "too-young": ["بايزو لمن بلغوا 18 سنة", "إلى الرئيسية", "/"],
  "already-on-payzo": ["لديك حساب آخر في بايزو", "إلى ملفي", "/me"],
  "another-person": ["الحساب مربوط بشخص آخر", "اختر البنك", "/link"],
  "bank-silent": ["البنك لا يجيب الآن", "حاول مرة أخرى", "/link"],
  "unknown-bank": ["انتهى هذا الربط", "ابدأ من جديد", "/link"],
} as const

const refuse = (page: Page, address: string, type: string) =>
  page.route(address, (route) =>
    route.fulfill({
      status: 400,
      contentType: "application/problem+json",
      json: { type: `/problems/${type}`, title: "No", status: 400 },
    }),
  )

test("the bank's answer stays nowhere: not in the history, in requests, on the phone or in a log", async ({
  page,
}) => {
  test.slow()
  const requests: Request[] = []
  page.on("request", (request) => requests.push(request))
  await page.goto("/")
  await linkOnScreen(page)
  // What the app measures goes out every few seconds, and only if there is something.
  const telemetry = page.waitForRequest("**/telemetry/v1/traces", {
    timeout: 60_000,
  })
  await page.getByRole("link", { name: "ملفي" }).tap()

  const back = requests.find((it) => it.url().includes("/bank-link/"))!
  const answer = new URL(back.url()).searchParams
  const secrets = [answer.get("code")!, answer.get("state")!]
  for (const secret of secrets) expect(secret.length).toBeGreaterThan(20)
  const giveAway = (text: string | null) =>
    secrets.some((secret) => text?.includes(secret))

  // The browser opens the address, and the app hands the answer to the server. Nothing else has it.
  await telemetry
  const later = requests.slice(requests.indexOf(back) + 1)
  const carriers = []
  for (const request of later)
    if (
      giveAway(request.url()) ||
      giveAway(request.postData()) ||
      giveAway(JSON.stringify(await request.allHeaders()))
    )
      carriers.push(new URL(request.url()).pathname)
  expect(carriers).toEqual(["/api/v1/bank-links/answer"])

  // Going back doesn't lead there, and nothing on the phone remembers it.
  const visited = await page.evaluate(() =>
    navigation.entries().map(({ url }) => url),
  )
  expect(visited.length).toBeGreaterThan(1)
  expect(visited.filter((url) => url?.includes("bank-link"))).toEqual([])
  const kept = await page.evaluate(async () => {
    const files = []
    for (const name of await caches.keys())
      for (const { url } of await (await caches.open(name)).keys())
        files.push(url)
    return JSON.stringify([
      files,
      Object.entries(localStorage),
      Object.entries(sessionStorage),
      document.referrer,
      document.cookie,
    ])
  })
  expect(giveAway(kept)).toBe(false)
  expect(kept).not.toContain("bank-link")

  const logs = compose("logs", "--no-color")
  expect(logs).toContain("Application started")
  expect(giveAway(logs)).toBe(false)
})

test("the bank's pages are on another site, and the way back works from there all the same", async ({
  page,
  baseURL,
}) => {
  await page.goto("/link")
  await goToBank(page)
  await page.waitForURL(atTheBank)
  expect(new URL(page.url()).hostname).not.toBe(new URL(baseURL!).hostname)
  // It looks like another place too: not our ground, and not our letters.
  const body = page.locator("body")
  await expect(body).toHaveCSS("background-color", "rgb(255, 255, 255)")
  await expect(body).toHaveCSS("font-family", /^system-ui/)
  const back = page.waitForRequest(
    (request) =>
      request.isNavigationRequest() && request.url().includes("/bank-link/"),
  )
  await page.getByRole("button", { name: "افتح حساباً تجريبياً" }).tap()
  await page.getByRole("button", { name: "أوافق" }).tap()

  // The browser keeps the cookie of the session to itself, because this comes from another site.
  const { cookie = "" } = await (await back).allHeaders()
  expect(cookie).not.toContain("payzo-session")
  await expect(page.getByText("تم ربط حسابك.")).toBeVisible()
})

test("whoever cancels at the bank reads what to do next", async ({ page }) => {
  await page.goto("/link")
  await goToBank(page, "بنك الغيمة التجريبي")
  await page.getByRole("button", { name: "افتح حساباً تجريبياً" }).tap()
  await page.getByRole("button", { name: "إلغاء" }).tap()

  await expect(title(page)).toHaveText("لم تربط حسابك")
  await page.getByRole("link", { name: "اختر البنك" }).tap()
  await expect(page).toHaveURL("/link")
  // The way back in the browser doesn't lead to the message again.
  await goToBank(page, "بنك الغيمة التجريبي")
  await page.waitForURL(atTheBank)
  await expect(
    page.getByRole("button", { name: /^المتابعة بحساب/ }),
  ).toBeVisible()
})

test("somebody who comes back from the bank with the browser's button can choose again", async ({
  page,
}) => {
  await page.goto("/link")
  await goToBank(page)
  await page.waitForURL(atTheBank)
  await page.goBack()
  await expect(page.getByText("جارٍ فتح صفحة البنك…")).toBeHidden()
  await goToBank(page)
  await page.waitForURL(atTheBank)
})

test("a second tap at the bank does nothing more", async ({ page }) => {
  await page.goto("/link")
  await goToBank(page)
  await page
    .getByRole("button", { name: "افتح حساباً تجريبياً" })
    .dblclick({ delay: 5 })
  await page.getByRole("button", { name: "أوافق" }).dblclick({ delay: 5 })
  await expect(page.getByText("تم ربط حسابك.")).toBeVisible()

  await page.getByRole("link", { name: "اربط حساباً آخر" }).tap()
  await goToBank(page)
  await page.waitForURL(atTheBank)
  await expect(
    page.getByRole("button", { name: /^المتابعة بحساب/ }),
  ).toHaveCount(1)
})

for (const [type, [heading, next, path]] of Object.entries(REFUSALS)) {
  test(`a refusal says what to do next: ${type}`, async ({ page }) => {
    await refuse(page, ANSWER, type)
    await page.goto(BACK)

    await expect(title(page)).toHaveText(heading)
    await expect(page).toHaveURL("/bank-link/test-banks")
    await expect(page.getByText("أموال تجريبية")).toBeVisible()
    await page.getByRole("main").getByRole("link", { name: next }).tap()
    await expect(page).toHaveURL(path)
  })
}

test("a link that began in the app on the home screen can't end in the browser, and the browser says so", async ({
  page,
  browser,
  baseURL,
}) => {
  await page.goto("/link")
  await goToBank(page)
  await page.getByRole("button", { name: "افتح حساباً تجريبياً" }).tap()
  const back = page.waitForRequest(
    (request) =>
      request.isNavigationRequest() && request.url().includes("/bank-link/"),
  )
  await page.getByRole("button", { name: "أوافق" }).tap()
  const address = (await back).url()

  // Nobody is signed in there.
  const context = await browser.newContext({ baseURL })
  const safari = await context.newPage()
  await safari.goto(address)
  await expect(title(safari)).toHaveText("أكمل من حيث بدأت")
  await expect(safari).toHaveURL("/bank-link/test-banks")
  await safari.getByRole("link", { name: "سجّل الدخول هنا" }).tap()
  await expect(safari).toHaveURL("/sign-in")

  // Somebody else is.
  await signUp(safari)
  await safari.goto(address)
  await expect(title(safari)).toHaveText("انتهى هذا الربط")
  await context.close()
})

for (const [who, clockGoesOn] of [
  ["the app and the server", true],
  ["only the server", false],
] as const)
  test(`somebody who needs long at the bank unlocks the app, and the link goes on: locked by ${who}`, async ({
    page,
  }) => {
    if (clockGoesOn) await page.clock.install()
    const number = await signUp(page)
    await page.goto("/link")
    await goToBank(page)
    await page.getByRole("button", { name: "افتح حساباً تجريبياً" }).tap()
    await page.getByRole("button", { name: "أوافق" }).waitFor()
    lockOnServer(number)
    if (clockGoesOn) await page.clock.fastForward("05:01")
    await page.getByRole("button", { name: "أوافق" }).tap()

    await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
    await expect(page).toHaveURL("/bank-link/test-banks")
    await expect(page.getByRole("navigation")).toBeHidden()
    await tapPin(page, "135790")
    await expect(page.getByRole("alert")).toBeVisible()
    await tapPin(page)

    await expect(page.getByText("تم ربط حسابك.")).toBeVisible()
    await expect(page).toHaveURL("/")
    await expect(page.getByRole("main").getByRole("listitem")).toHaveCount(1)
  })

test("when the answer can't reach Payzo, the person can try again", async ({
  page,
}) => {
  await page.goto("/")
  let lost = 0
  await page.route(ANSWER, async (route) => {
    // The first one arrives, but nobody hears back. That is the worst case.
    if (lost++ === 0) {
      await route.fetch()
      await route.abort()
    } else await route.continue()
  })
  await page.getByRole("link", { name: "اربط حسابي" }).tap()
  await goToBank(page)
  await page.getByRole("button", { name: "افتح حساباً تجريبياً" }).tap()
  await page.getByRole("button", { name: "أوافق" }).tap()

  await expect(title(page)).toHaveText("تعذّر الاتصال ببايزو الآن")
  await page.getByRole("button", { name: "حاول مرة أخرى" }).tap()

  await expect(page).toHaveURL("/")
  await expect(page.getByRole("main").getByRole("listitem")).toHaveText([
    /^بنك الياسمين/,
  ])
  await expect(page.getByText(UNSURE)).toBeVisible()
})

test("when nobody knows how a link ended, and there is none, Home says so once", async ({
  page,
}) => {
  await page.route(
    ANSWER,
    (route) => route.fulfill({ status: 500, json: { status: 500 } }),
    { times: 1 },
  )
  await page.goto(BACK)
  const again = page.getByRole("button", { name: "حاول مرة أخرى" })
  await again.waitFor() // so the first try has got its error
  await refuse(page, ANSWER, "link-over")
  await again.tap()

  await expect(page).toHaveURL("/")
  await expect(page.getByText(UNSURE)).toBeVisible()
  await expect(page.getByRole("link", { name: "اربط حسابي" })).toBeVisible()
  await page.reload()
  await expect(page.getByRole("link", { name: "اربط حسابي" })).toBeVisible()
  await expect(page.getByText(UNSURE)).toBeHidden()
})

test("while the bank is asked, something moves, except for people who want no motion", async ({
  page,
}) => {
  await page.route(ANSWER, () => undefined) // no answer yet
  await page.goto(BACK)
  await expect(title(page)).toHaveText("نُكمل ربط حسابك")

  const dots = page.locator("[data-slot=waiting] > *")
  await expect(dots).toHaveCount(3)
  const moving = () =>
    dots.evaluateAll(
      (all) => all.filter((dot) => dot.getAnimations().length > 0).length,
    )
  await expect.poll(moving).toBe(3)
  await page.emulateMedia({ reducedMotion: "reduce" })
  await expect.poll(moving).toBe(0)
  for (const dot of await dots.all()) await expect(dot).toBeVisible()
  await expect(page.getByRole("main").getByRole("status")).toHaveText(
    "جارٍ التحميل…",
  )
})

test("somebody with all their test accounts at another bank reads it, and finds the way back", async ({
  page,
}) => {
  await page.goto("/")
  for (let i = 0; i < 4; i++) await linkOnScreen(page)

  await page.goto("/link")
  await goToBank(page, "بنك الغيمة التجريبي")
  await expect(page.getByText("كلها في بنوك أخرى")).toBeVisible()
  await expectAccessible(page)
  await page.getByRole("button", { name: "إلغاء" }).tap()

  await expect(title(page)).toHaveText("لم تربط حسابك")
})

test("a bank that doesn't answer, or too many tries, is said beside the banks", async ({
  page,
}) => {
  await page.goto("/link")
  const problem = page.getByRole("alert")
  for (const [type, words] of [
    ["bank-silent", "البنك لا يجيب الآن."],
    ["too-many-links", "بدأت الربط مرات كثيرة."],
    ["link-refused", "لم يقبل البنك الطلب."],
    ["approval-needed", "أكّد مرة أخرى أنك أنت."],
  ] as const) {
    await refuse(page, "**/api/v1/bank-links", type)
    await goToBank(page)
    await expect(problem).toContainText(words)
    await page.unroute("**/api/v1/bank-links")
  }
  await page.route("**/api/v1/bank-links", (route) => route.abort())
  await goToBank(page)
  await expect(problem).toContainText("تأكد من اتصالك بالإنترنت")
})

for (const { language, theme } of LOOKS) {
  test(`the bank's pages and every refusal are accessible and fit: ${language}, ${theme}`, async ({
    page,
  }) => {
    test.slow()
    await page.setViewportSize({ width: 360, height: 640 })
    await page.emulateMedia({ colorScheme: theme, reducedMotion: "reduce" })
    await page.addInitScript((settings) => {
      localStorage.setItem("payzo.preferences", settings)
    }, JSON.stringify({ language, theme }))
    const check = async () => {
      await expect(page.locator("html")).toHaveAttribute(
        "dir",
        language === "ar" ? "rtl" : "ltr",
      )
      await expect(page.locator("html")).toHaveAttribute("lang", language)
      await expectAccessible(page)
      await expectFits(page)
    }

    await page.goto("/link")
    await page.getByRole("main").getByRole("listitem").first().waitFor()
    await page.getByRole("main").getByRole("listitem").first().tap()
    await page.getByRole("button", { name: "1", exact: true }).waitFor()
    await check()
    await tapPin(page)
    await page.waitForURL(atTheBank)
    await check()
    await page.getByRole("button").first().tap()
    await expect(page.getByRole("button")).toHaveCount(2)
    await check()
    await page.goto(new URL("/link-problem", page.url()).href)
    await check()

    for (const type of Object.keys(REFUSALS)) {
      await refuse(page, ANSWER, type)
      await page.goto(BACK)
      await title(page).waitFor()
      await expectAccessible(page)
      await expectFits(page)
      await page.unroute(ANSWER)
    }

    await page.goto("/")
    await page.getByRole("link", { name: /^(اربط حسابي|Link my bank)$/ }).tap()
    await page.getByRole("main").getByRole("listitem").first().tap()
    await tapPin(page)
    await page.waitForURL(atTheBank)
    await page.getByRole("button").first().tap()
    await page.getByRole("button").first().tap()
    await page.getByRole("status").filter({ hasText: /./ }).waitFor()
    await expectAccessible(page)
    await expectFits(page)
    await expectFocusInSight(page)
  })
}
