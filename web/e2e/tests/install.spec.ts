import { chromium, devices, expect, type Page } from "@playwright/test"
import { signUp, signUpOnScreen, test } from "../customer.ts"

// No test can press the buttons of an iPhone, or say yes to the browser's own question. The tests
// check everything the app does up to that point, and the first one installs it for real.

const CARD = "أضف بايزو إلى تطبيقاتك"
const SAFARI = devices["iPhone 15"].userAgent
const IPAD =
  "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.5 Safari/605.1.15"

const card = (page: Page) =>
  page
    .locator("[data-slot=card]")
    .filter({ has: page.getByRole("heading", { name: CARD }) })
/** The app can't remember anything more. */
const fillPhone = (page: Page) =>
  page.addInitScript(() => {
    Storage.prototype.setItem = () => {
      throw new DOMException("full", "QuotaExceededError")
    }
  })
const openMe = (page: Page) => page.getByRole("link", { name: "ملفي" }).tap()

test("the app can be installed, and then opens as an app of its own", async ({
  baseURL,
}, testInfo) => {
  // A browser with a memory: the private windows of the other tests can't install anything.
  const browser = await chromium.launchPersistentContext(
    testInfo.outputPath("profile"),
    {
      ...devices["Pixel 7"],
      baseURL,
      channel: "chromium",
      executablePath: process.env.PLAYWRIGHT_CHROMIUM_PATH,
    },
  )
  const manifestId = `${baseURL}/`
  const page = browser.pages()[0]!
  await signUp(page)
  await page.goto(manifestId)
  await expect(card(page)).toBeVisible() // the browser itself said that it can

  const session = await browser.newCDPSession(page)
  await session.send("PWA.install", {
    manifestId,
    installUrlOrBundleUrl: manifestId,
  })
  // In a browser with windows, a person's yes does this too.
  await session.send("PWA.changeAppUserSettings", {
    manifestId,
    displayMode: "standalone",
  })
  const opens = browser.waitForEvent("page")
  await session.send("PWA.launch", { manifestId })
  const app = await opens

  await app.getByRole("heading", { level: 1 }).waitFor()
  await expect
    .poll(() =>
      app.evaluate(() => matchMedia("(display-mode: standalone)").matches),
    )
    .toBe(true)
  // An iPhone always offers its guide, except in the installed app. So from here on, this is one.
  await (
    await browser.newCDPSession(app)
  ).send("Emulation.setUserAgentOverride", { userAgent: SAFARI })
  await app.reload()
  await app.getByRole("heading", { level: 1 }).waitFor()
  await expect(app.getByRole("navigation")).toBeVisible() // still signed in
  await expect(card(app)).toBeHidden()
  await browser.close()
})

test("on the home screen, the app has its Arabic name", async ({ page }) => {
  await page.goto("/")
  const session = await page.context().newCDPSession(page)
  const { url, data, errors } = await session.send("Page.getAppManifest")

  expect(errors).toEqual([])
  expect(new URL(url).pathname).toBe("/manifest.webmanifest")
  expect(JSON.parse(data!)).toMatchObject({
    id: "/",
    name: "بايزو",
    short_name: "بايزو",
    start_url: "/",
    scope: "/",
    display: "standalone",
    lang: "ar",
    dir: "rtl",
  })
})

test("the app has an icon in every size that phones ask for", async ({
  page,
}) => {
  await page.goto("/")
  const { data } = await (
    await page.context().newCDPSession(page)
  ).send("Page.getAppManifest")
  const { icons } = JSON.parse(data!) as {
    icons: { src: string; sizes: string; type: string; purpose?: string }[]
  }

  expect(
    icons.map(({ sizes, purpose = "any" }) => `${sizes} ${purpose}`),
  ).toEqual(["192x192 any", "512x512 any", "512x512 maskable"])
  for (const { src, sizes } of icons)
    expect((await pictureOf(page, src)).size).toBe(sizes)

  // Android cuts this one into its own shape, but never into the circle of 80% in the middle.
  const maskable = await pictureOf(page, icons[2]!.src)
  expect(maskable.coloursOutsideCircle).toEqual(["242,106,33,255"])

  // An iPhone makes what is see-through black, so this one has a colour everywhere.
  const apple = await page
    .locator("link[rel=apple-touch-icon]")
    .getAttribute("href")
  const { size, seeThrough } = await pictureOf(page, apple!)
  expect(size).toBe("180x180")
  expect(seeThrough).toBe(false)
})

const pictureOf = (page: Page, address: string) =>
  page.evaluate(async (src) => {
    const image = new Image()
    image.src = src
    await image.decode()
    const { width, height } = image
    const canvas = new OffscreenCanvas(width, height).getContext("2d")!
    canvas.drawImage(image, 0, 0)
    const { data } = canvas.getImageData(0, 0, width, height)
    const outside = new Set<string>()
    let seeThrough = false
    for (let y = 0; y < height; y++) {
      for (let x = 0; x < width; x++) {
        const pixel = data.slice((y * width + x) * 4, (y * width + x) * 4 + 4)
        if (pixel[3]! < 255) seeThrough = true
        if (Math.hypot(x - width / 2, y - height / 2) > width * 0.4)
          outside.add(pixel.join(","))
      }
    }
    return {
      size: `${width}x${height}`,
      coloursOutsideCircle: [...outside],
      seeThrough,
    }
  }, address)

test.describe("in a browser that can ask the person itself", () => {
  /** What Chrome does when the app can be installed. The answer comes when the test gives it. */
  const canInstall = (page: Page) =>
    page.evaluate(() => {
      const asked: string[] = []
      const event = new Event("beforeinstallprompt", { cancelable: true })
      const answered = new Promise((resolve, reject) => {
        Object.assign(window, {
          asked,
          answer: (outcome: string) => {
            if (outcome === "failed") reject(new DOMException("no"))
            else resolve({ outcome })
          },
        })
      })
      Object.assign(event, {
        prompt: () => {
          asked.push(navigator.userActivation.isActive ? "tap" : "no tap")
          return answered
        },
      })
      window.dispatchEvent(event)
      return event.defaultPrevented
    })
  const answer = (page: Page, outcome: "accepted" | "dismissed" | "failed") =>
    page.evaluate(`answer("${outcome}")`)

  test("Home offers it, and one tap opens the browser's question", async ({
    page,
  }) => {
    await page.goto("/")
    await page.getByRole("heading", { level: 1 }).waitFor()
    await expect(card(page)).toBeHidden()

    expect(await canInstall(page)).toBe(true) // the browser keeps its own banner to itself
    await card(page).getByRole("button", { name: "إضافة" }).dblclick()

    expect(await page.evaluate("asked")).toEqual(["tap"])
    await answer(page, "accepted")
    await expect(card(page)).toBeHidden()
    await openMe(page)
    await expect(page.getByRole("heading", { name: "ملفي" })).toBeVisible()
    await expect(page.getByRole("button", { name: CARD })).toBeHidden()
  })

  test("somebody who says no isn't asked on Home again, and finds it in Me", async ({
    page,
  }) => {
    await page.goto("/")
    await canInstall(page)
    await card(page).getByRole("button", { name: "إضافة" }).tap()
    await answer(page, "dismissed")
    await expect(card(page)).toBeHidden()

    await page.reload()
    await page.getByRole("heading", { level: 1 }).waitFor()
    await canInstall(page)
    await openMe(page)
    await expect(page.getByRole("button", { name: CARD })).toBeVisible()
    await page.getByRole("link", { name: "الرئيسية" }).tap()
    await page.getByRole("heading", { level: 1 }).waitFor()
    await expect(card(page)).toBeHidden()

    await openMe(page)
    await page.getByRole("button", { name: CARD }).tap()
    expect(await page.evaluate("asked")).toEqual(["tap"])
  })

  test("when the browser doesn't ask, the app says what to do, once", async ({
    page,
  }) => {
    await page.goto("/")
    await canInstall(page)
    await card(page).getByRole("button", { name: "إضافة" }).focus()
    await page.keyboard.press("Enter")
    await answer(page, "failed")

    await expect(card(page).getByRole("alert")).toHaveText(
      "لم يظهر سؤال المتصفح. أضف بايزو من قائمة المتصفح.",
    )
    await expect(card(page).getByRole("button", { name: "إضافة" })).toBeHidden()
    await expect(page.getByRole("main")).toBeFocused()

    // It can't be asked a second time, so Me has nothing to offer.
    await openMe(page)
    await expect(page.getByRole("heading", { name: "ملفي" })).toBeVisible()
    await expect(page.getByRole("button", { name: CARD })).toBeHidden()
    await expect(page.getByRole("alert")).toBeHidden()
  })

  test("after the question in Me, a keyboard goes on from the content", async ({
    page,
  }) => {
    await page.goto("/me")
    await page.getByRole("heading", { level: 1 }).waitFor()
    await canInstall(page)
    await page.getByRole("button", { name: CARD }).focus()
    await page.keyboard.press("Enter")
    await answer(page, "dismissed")

    await expect(page.getByRole("button", { name: CARD })).toBeHidden()
    await expect(page.getByRole("main")).toBeFocused()
  })

  test("on a full phone, the browser's question works all the same", async ({
    page,
  }) => {
    await fillPhone(page)
    await page.goto("/me")
    await page.getByRole("heading", { level: 1 }).waitFor()
    await canInstall(page)
    await page.getByRole("button", { name: CARD }).tap()
    await answer(page, "accepted")

    await expect(page.getByRole("button", { name: CARD })).toBeHidden()
    await expect(page.getByRole("alert")).toBeHidden()
  })

  test("after installing it from the browser's own menu, nothing offers it", async ({
    page,
  }) => {
    await page.goto("/")
    await canInstall(page)
    await expect(card(page)).toBeVisible()

    await page.evaluate(() => window.dispatchEvent(new Event("appinstalled")))

    await expect(card(page)).toBeHidden()
  })
})

for (const [device, userAgent] of [
  ["an iPhone", SAFARI],
  ["an iPad, which says it is a Mac", IPAD],
] as const) {
  test.describe(`in Safari on ${device}`, () => {
    test.use({ userAgent })

    test("a guide shows how to add the app, and stays in Me", async ({
      page,
    }) => {
      // A screen for several fingers. No Mac has one.
      await page.addInitScript(() => {
        Object.defineProperty(navigator, "maxTouchPoints", { value: 5 })
      })
      await page.goto("/")
      await card(page).getByRole("button", { name: "كيف أضيفه؟" }).tap()

      const guide = page.getByRole("dialog")
      await expect(guide.getByRole("listitem")).toHaveCount(3)
      await expect(guide).toContainText("المشاركة")
      await expect(guide).toContainText("Add to Home Screen") // this phone's own words
      await guide.getByRole("button", { name: "إغلاق" }).tap()

      // Whoever has read it isn't offered it again, but can find it.
      await expect(card(page)).toBeHidden()
      await page.reload()
      await page.getByRole("heading", { level: 1 }).waitFor()
      await expect(card(page)).toBeHidden()
      await openMe(page)
      await page.getByRole("button", { name: CARD }).tap()
      await expect(guide.getByRole("listitem")).toHaveCount(3)
    })
  })
}

test.describe("on an iPhone", () => {
  test.use({ userAgent: SAFARI })

  test("the guide closes with its screen, and doesn't open on another one", async ({
    page,
  }) => {
    await page.goto("/me")
    await page.getByRole("link", { name: "الرئيسية" }).tap()
    await card(page).getByRole("button", { name: "كيف أضيفه؟" }).tap()
    await expect(page.getByRole("dialog")).toBeVisible()

    await page.goBack()
    await expect(page.getByRole("heading", { name: "ملفي" })).toBeVisible()
    await expect(page.getByRole("dialog")).toBeHidden()
    await expect(page.getByRole("button", { name: CARD })).toBeVisible()
  })

  test("on a full phone, the guide opens all the same", async ({ page }) => {
    await fillPhone(page)
    await page.goto("/")
    await card(page).getByRole("button", { name: "كيف أضيفه؟" }).tap()
    const guide = page.getByRole("dialog")
    await expect(guide.getByRole("listitem")).toHaveCount(3)
    await guide.getByRole("button", { name: "إغلاق" }).tap()
    await expect(card(page)).toBeHidden()

    await openMe(page)
    await page.getByRole("button", { name: CARD }).tap()
    await expect(guide.getByRole("listitem")).toHaveCount(3)
  })

  test("the offer can be put away without reading the guide", async ({
    page,
  }) => {
    await page.goto("/")
    await card(page).getByRole("button", { name: "إخفاء" }).tap()
    await expect(card(page)).toBeHidden()

    await page.reload()
    await page.getByRole("heading", { level: 1 }).waitFor()
    await expect(card(page)).toBeHidden()
    await openMe(page)
    await expect(page.getByRole("button", { name: CARD })).toBeVisible()
  })

  test.describe("set to Arabic", () => {
    test.use({ locale: "ar-SY" })

    test("the guide uses the words of the phone's own menu", async ({
      page,
    }) => {
      await page.goto("/me")
      await page.getByRole("button", { name: CARD }).tap()

      const guide = page.getByRole("dialog")
      await expect(guide).toContainText("إضافة إلى الشاشة الرئيسية")
      // Only iPhones with iOS 26 or newer have this one.
      await expect(guide).toContainText("إن رأيت فتح كتطبيق ويب فاتركه مفعّلاً")
    })
  })

  test("once it is installed, nothing offers it", async ({ page }) => {
    // How an iPhone tells the installed app apart from Safari.
    await page.addInitScript(() => {
      Object.defineProperty(navigator, "standalone", { value: true })
    })
    await signUpOnScreen(page) // an installed app has a sign-in of its own
    await page.goto("/")
    await page.getByRole("heading", { level: 1 }).waitFor()
    await expect(card(page)).toBeHidden()
    await openMe(page)
    await expect(page.getByRole("heading", { name: "ملفي" })).toBeVisible()
    await expect(page.getByRole("button", { name: CARD })).toBeHidden()
  })

  test.describe("inside another app, such as Telegram", () => {
    test.use({ permissions: ["clipboard-read", "clipboard-write"] })
    test.beforeEach(async ({ page }) => {
      // Telegram's browser gives the same name as Safari. But only a real browser has this feature.
      await page.addInitScript(() => {
        Reflect.deleteProperty(Navigator.prototype, "serviceWorker")
      })
    })

    test("the app says to open it in Safari, and copies the address", async ({
      page,
      baseURL,
    }) => {
      await page.goto("/")
      await card(page).getByRole("button", { name: "كيف أضيفه؟" }).tap()

      const guide = page.getByRole("dialog")
      await expect(guide).toContainText("افتح بايزو في سفاري")
      await expect(guide).toContainText(new URL(baseURL!).host)
      await guide.getByRole("button", { name: "انسخ الرابط" }).tap()
      await expect(guide.getByRole("status")).toHaveText("نُسخ الرابط.")
    })

    test("when the address can't be copied, the app says what to do", async ({
      page,
    }) => {
      await page.addInitScript(() => {
        navigator.clipboard.writeText = () =>
          Promise.reject(new DOMException("no", "NotAllowedError"))
      })
      await page.goto("/")
      await card(page).getByRole("button", { name: "كيف أضيفه؟" }).tap()
      const guide = page.getByRole("dialog")
      await guide.getByRole("button", { name: "انسخ الرابط" }).tap()

      await expect(guide.getByRole("status")).toContainText("تعذّر النسخ")
    })
  })
})

test("a browser that can't install the app doesn't offer it", async ({
  page,
}) => {
  await page.goto("/")
  await page.getByRole("heading", { level: 1 }).waitFor()
  await expect(card(page)).toBeHidden()
  await openMe(page)
  await expect(page.getByRole("heading", { name: "ملفي" })).toBeVisible()
  await expect(page.getByRole("button", { name: CARD })).toBeHidden()
})
