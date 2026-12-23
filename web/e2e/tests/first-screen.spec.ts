import { expect, type Page, test as visitor } from "@playwright/test"
import {
  askingForCode,
  codeFor,
  FIRST_SCREEN,
  signUp,
  start,
  tapPin,
  test as customer,
} from "../customer.ts"

const title = (page: Page) => page.getByRole("heading", { level: 1 })
const startLink = (page: Page) =>
  page.getByRole("link", { name: "ابدأ برقم هاتفك" })
const number = (page: Page) => page.getByLabel("رقم الهاتف")
/** The things around the logo: a note and four coins. */
const things = (page: Page) => page.locator("[data-thing] img")
const FIRST_STEP = "ما رقم هاتفك؟"
const HOME = "أهلاً بك في بايزو"

/** Playwright can't hold a file back that the service worker has kept. */
visitor.use({ serviceWorkers: "block" })
customer.use({ serviceWorkers: "block" })

/** Everything that moves now, and what it changes. */
const moving = (page: Page) =>
  page.evaluate(() =>
    document
      .getAnimations()
      .filter((it) => !(it instanceof CSSTransition))
      .flatMap(({ effect }) =>
        (effect as KeyframeEffect).getKeyframes().flatMap(Object.keys),
      ),
  )

/** Nothing moves any more. */
const settled = async (page: Page) => {
  await expect.poll(() => moving(page), { timeout: 10_000 }).toEqual([])
}

visitor(
  "the first screen says what Payzo does, and lacks nothing when no picture comes",
  async ({ page }) => {
    await page.route(/\.(avif|webp)$/, (route) => route.abort())
    await page.goto("/")

    await expect(page).toHaveURL("/welcome")
    await expect(title(page)).toHaveText(FIRST_SCREEN)
    await expect(page.getByRole("main")).toContainText("بالليرة، في ثوانٍ.")
    await expect(page.locator("svg[viewBox='0 0 100 100']")).toBeVisible()
    await expect(things(page)).toHaveCount(0)
    await expect(startLink(page)).toBeInViewport()

    // Whoever has an account goes the same way, because the server knows who has one.
    await page.getByRole("link", { name: "لديّ حساب" }).tap()
    await expect(title(page)).toHaveText(FIRST_STEP)
  },
)

visitor(
  "the pictures come after the words, the money last, and nothing moves for them",
  async ({ page }) => {
    await page.emulateMedia({ reducedMotion: "reduce" })
    let deliver = () => {}
    const delayed = new Promise<void>((resolve) => (deliver = resolve))
    const asked: string[] = []
    await page.route(/\.(avif|webp)$/, async (route) => {
      asked.push(new URL(route.request().url()).pathname)
      await delayed
      await route.continue()
    })
    await page.goto("/")
    await expect.poll(() => asked.length).toBe(2)
    const places = async () => [
      await title(page).boundingBox(),
      await startLink(page).boundingBox(),
    ]
    const before = await places()
    expect(asked.join()).toMatch(
      /letters-light.*ball-light|ball-light.*letters-light/,
    )

    deliver()

    await expect(things(page)).toHaveCount(5)
    for (const thing of await things(page).all())
      await expect
        .poll(() => thing.evaluate((it: HTMLImageElement) => it.naturalWidth))
        .toBeGreaterThan(0)
    expect(await places()).toEqual(before)
  },
)

visitor(
  "Start works at any moment, and only what moves cheaply is moved",
  async ({ page }) => {
    await page.goto("/")
    await expect(startLink(page)).toBeAttached()
    const changed = new Set(await moving(page))
    // Right away, while everything is still on its way to its place.
    await startLink(page).dispatchEvent("click")
    await expect(title(page)).toHaveText(FIRST_STEP)
    for (const property of await moving(page)) changed.add(property)
    for (const always of ["offset", "computedOffset", "easing", "composite"])
      changed.delete(always)
    expect(changed).toContain("transform")
    for (const property of changed)
      expect(["transform", "opacity", "visibility", "zIndex"]).toContain(
        property,
      )

    await number(page).tap()
    await page.keyboard.type("0944")
    await expect(number(page)).toHaveValue("0944")
    await settled(page)
  },
)

visitor(
  "a finger hits Start at any moment, also while the first screen is still coming",
  async ({ page }) => {
    visitor.slow()
    await page.goto("/")
    await settled(page)
    const { x, y, width, height } = (await startLink(page).boundingBox())!
    const touch = () => page.touchscreen.tap(x + width / 2, y + height / 2)

    for (const moment of [0, 150, 300, 500]) {
      await visitor.step(`${moment} ms after the app opens`, async () => {
        await page.goto("/")
        await startLink(page).waitFor({ state: "attached" })
        await page.waitForTimeout(moment)
        await touch()
        await expect(title(page)).toHaveText(FIRST_STEP)
      })
      await visitor.step(`${moment} ms after going back`, async () => {
        await settled(page)
        await page.goBack()
        await startLink(page).waitFor({ state: "attached" })
        await page.waitForTimeout(moment)
        await touch()
        await expect(title(page)).toHaveText(FIRST_STEP)
      })
    }
  },
)

visitor("what is typed right after Start isn't lost", async ({ page }) => {
  await page.goto("/")
  await settled(page)
  await start(page)
  await expect(title(page)).toHaveText(FIRST_STEP)

  // The screen is still moving.
  await page.keyboard.type("0944")

  await expect(number(page)).toHaveValue("0944")
})

visitor(
  "whoever taps something else right after Start doesn't get the phone's keyboard",
  async ({ page }) => {
    await page.goto("/")
    await settled(page)
    await page.evaluate(() => {
      Object.assign(window, { focused: [] })
      document.addEventListener("focusin", ({ target }) => {
        const { focused } = window as unknown as { focused: string[] }
        focused.push((target as Element).tagName)
      })
    })
    await start(page)
    await page.getByRole("button", { name: "English" }).tap()
    await expect(title(page)).toHaveText("What’s your phone number?")
    await settled(page)

    const focused = await page.evaluate(
      () => (window as unknown as { focused: string[] }).focused,
    )
    expect(focused).toContain("MAIN")
    expect(focused).not.toContain("INPUT")
  },
)

visitor(
  "where there is no room for the bar, the first screen goes and comes without a movement",
  async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 400 })
    const movements = () =>
      page
        .locator("[data-part=place]")
        .evaluate((place) => place.getAnimations().length)
    await page.goto("/")
    await settled(page)

    await startLink(page).tap()
    await expect(title(page)).toHaveText(FIRST_STEP)
    expect(await movements()).toBe(0)
    await expect(number(page)).toBeFocused()

    await page.goBack()
    await expect(title(page)).toHaveText(FIRST_SCREEN)
    expect(await movements()).toBe(0)
  },
)

visitor("a tap ends the movement of Start", async ({ page }) => {
  await page.goto("/")
  await settled(page)

  // All in one go, because the whole movement takes less than a second.
  const [before, after] = await page.evaluate(async () => {
    const shrinking = () =>
      document.querySelector("[data-part=place]")!.getAnimations().length
    document.querySelector<HTMLElement>("main a[href='/sign-in']")!.click()
    while (!document.querySelector("[data-stage=bar]"))
      await new Promise(requestAnimationFrame)
    const before = shrinking()
    window.dispatchEvent(new PointerEvent("pointerdown"))
    return [before, shrinking()]
  })

  expect([before, after]).toEqual([1, 0])
})

visitor(
  "after Start, the number can be typed at once, and going back brings the first screen",
  async ({ page }) => {
    await page.goto("/")
    await start(page)
    await expect(number(page)).toBeFocused()
    await expect(page.getByRole("navigation")).toHaveCount(0)

    await page.getByRole("link", { name: "رجوع" }).tap()
    await expect(title(page)).toHaveText(FIRST_SCREEN)
    await start(page)
    await expect(title(page)).toHaveText(FIRST_STEP)
    await page.goBack()
    await expect(title(page)).toHaveText(FIRST_SCREEN)
    await page.goForward()
    await page.goBack()
    await page.goForward()

    await expect(title(page)).toHaveText(FIRST_STEP)
    await settled(page)
    // Nothing of the screens before is left.
    await expect(page.locator("[inert]")).toHaveCount(0)
    await expect(startLink(page)).toHaveCount(0)
  },
)

visitor(
  "with the last digit of the PIN, the bar becomes the one with the places, and is never gone",
  async ({ page }) => {
    const phone = await signUp(page)
    await page.context().clearCookies()
    await expect(await askingForCode(page.request, phone)).toBeOK()
    const code = await codeFor(page.request, phone)
    await expect(
      await page.request.post("/api/v1/sign-in/code/check", { data: { code } }),
    ).toBeOK()
    await page.goto("/sign-in/pin")
    await expect(page.locator("[data-stage=bar]")).toBeVisible()
    await page.waitForLoadState("networkidle")
    // Whatever isn't here yet comes late.
    await page.route("**/assets/*.js", async (route) => {
      await new Promise((resolve) => setTimeout(resolve, 300))
      await route.continue()
    })
    // Looks at every picture that the phone draws. React can also leave something in the page and hide it.
    await page.evaluate(() => {
      const seen = { pictures: 0, without: 0 }
      const look = () => {
        seen.pictures++
        const bars = [...document.querySelectorAll("[data-stage], nav")]
        if (!bars.some((bar) => bar.checkVisibility())) seen.without++
        requestAnimationFrame(look)
      }
      look()
      Object.assign(window, { seen })
    })

    await tapPin(page)

    await expect(title(page)).toHaveText(HOME)
    await expect(page.getByRole("navigation").getByRole("link")).toHaveCount(5)
    const seen = await page.evaluate(
      () => (window as unknown as { seen: Record<string, number> }).seen,
    )
    expect(seen.pictures).toBeGreaterThan(10)
    expect(seen.without).toBe(0)
    await settled(page)
    await expect(page.locator("[data-part=light]")).toHaveCount(0)
  },
)

visitor("without motion, everything lies in its place", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" })
  await page.goto("/")
  await expect(things(page)).toHaveCount(5)
  expect(await moving(page)).toEqual([])
  const picture = page.locator("[data-stage] [data-part=ball]")
  const large = (await picture.boundingBox())!

  await start(page)
  await expect(number(page)).toBeFocused()

  expect(await moving(page)).toEqual([])
  await expect(page.locator("[inert]")).toHaveCount(0)
  const small = (await picture.boundingBox())!
  expect(small.width).toBe(60) // as large as Scan
  expect(large.width).toBeGreaterThan(4 * small.width)
})

visitor(
  "where the phone's keyboard makes the page low, the bar leaves the room to the number",
  async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 640 })
    await page.goto("/sign-in")
    const bar = page.locator("[data-stage]")
    await expect(bar).toBeVisible()

    // Some browsers make the page lower for it, and others lay it over the page.
    await page.setViewportSize({ width: 360, height: 349 })

    await expect(bar).toBeHidden()
    await expect(number(page)).toBeInViewport({ ratio: 1 })
    const send = page.getByRole("button", { name: "أرسل الرمز" })
    await send.scrollIntoViewIfNeeded()
    await expect(send).toBeInViewport({ ratio: 1 })
    await expect(number(page)).toBeInViewport({ ratio: 1 })
  },
)

visitor(
  "whoever has signed in never sees the first screen again",
  async ({ page }) => {
    await signUp(page)
    await page.goto("/")
    await expect(title(page)).toHaveText(HOME)
    await page.goto("/welcome")
    await expect(title(page)).toHaveText(HOME)
  },
)

customer(
  "a customer downloads nothing of the first screen",
  async ({ page }) => {
    const files: string[] = []
    page.on("request", (request) => files.push(request.url()))
    await page.goto("/")
    await expect(title(page)).toHaveText(HOME)
    await page.waitForLoadState("networkidle")

    expect(files.filter((url) => url.includes("/assets/"))).not.toEqual([])
    expect(
      files.filter((url) => /first-screen|welcome-|coin|note-/.test(url)),
    ).toEqual([])
  },
)
