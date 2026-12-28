import { expect, type Locator, type Page } from "@playwright/test"
import {
  expectAccessible,
  expectFits,
  expectFocusInSight,
  expectOneSignal,
  LOOKS,
} from "../accessibility.ts"
import { codeOf, PAYZO_CODE, readCode } from "../codes.ts"
import { noArrivals, signUp, tapPin, waitUntilLocked } from "../customer.ts"
import {
  button,
  payQuietly,
  somebodyElse,
  test,
  title,
  withBank,
} from "../paying.ts"
import { LONG_NAME, withAccounts } from "../payments.ts"
import { openAndKeep, test as withServer } from "../release-server.ts"

// My own QR code, on Receive: whether a camera can read it, how it is shared, and that nobody else ever sees it.

const LABEL = /^رمزك\./
const code = (page: Page) => page.getByRole("img", { name: LABEL })
const MY_CODE = "**/api/v1/qr-code"
/** A person's code, as Payzo writes it. It leads to nobody. */
const SOME_CODE =
  "000201010211266200327efcdaee36324305b71a3990ab0278200122ABEiM0RVZneImaq7zN3u_w5204000053037605802SY5905Payzo6002SY63042B6A"

/** The code of somebody whom the server doesn't know, for how it looks. */
const withCode = async (page: Page, name = "رامي الخطيب") => {
  await withAccounts(page)
  await noArrivals(page)
  await page.route(MY_CODE, (route) =>
    route.fulfill({ json: { text: SOME_CODE, name } }),
  )
}

const pictureOf = (place: Locator) =>
  place.screenshot({ animations: "disabled" })

test("my code stands on Receive with my full name, and another reader than ours can read it", async ({
  page,
}) => {
  const { name } = await withBank(page)
  await page.getByRole("link", { name: "استلام" }).tap()

  await expect(title(page)).toHaveText("استلام")
  await expect(code(page)).toBeVisible()
  await expect(page.getByRole("heading", { level: 2 })).toHaveText(name)
  const text = await codeOf(page)
  expect(text).toMatch(PAYZO_CODE)
  expect(readCode(await pictureOf(code(page)))).toBe(text)
  // It is for cameras, and nobody has to read it or can copy it by accident.
  await expect(page.locator("body")).not.toContainText(text.slice(0, 20))
})

for (const { language, theme } of LOOKS) {
  test(`my code can be read in every look, also on a very narrow phone: ${language}, ${theme}`, async ({
    page,
  }) => {
    await page.addInitScript((settings) => {
      localStorage.setItem("payzo.preferences", settings)
    }, JSON.stringify({ language, theme }))
    await signUp(page)
    await withCode(page, LONG_NAME)
    await page.goto("/receive")
    const mine = page.locator("[data-part=code]").getByRole("img")
    await expect(mine).toBeVisible()

    expect(readCode(await pictureOf(mine))).toBe(SOME_CODE)
    await expectOneSignal(page)
    await expectAccessible(page)
    await expectFocusInSight(page)
    await expectFits(page)

    await page.setViewportSize({ width: 320, height: 568 })
    // The whole screen, as a camera sees it, and not only the code.
    await mine.scrollIntoViewIfNeeded()
    expect(readCode(await page.screenshot())).toBe(SOME_CODE)
    await page.emulateMedia({ forcedColors: "active" })
    expect(readCode(await pictureOf(mine))).toBe(SOME_CODE)
  })
}

/** What the browser does when somebody shares a picture. Chromium has no menu for it on a computer. */
const playShareMenu = (
  page: Page,
  answer: "takes it" | "closes it" | "fails",
) =>
  page.addInitScript((answer) => {
    const shared: string[] = []
    Object.assign(window, { shared })
    navigator.canShare = () => true
    navigator.share = async ({ files } = {}) => {
      if (answer === "closes it") throw new DOMException("No", "AbortError")
      if (answer === "fails") throw new DOMException("No", "DataError")
      const [file] = files!
      const bytes = new Uint8Array(await file!.arrayBuffer())
      shared.push(file!.name, btoa(String.fromCharCode(...bytes)))
    }
  }, answer)

const shared = (page: Page) =>
  page.evaluate(() => (window as unknown as { shared: string[] }).shared)

test("sharing gives the phone a picture with my code, and closing its menu is no mistake", async ({
  page,
}) => {
  await signUp(page)
  await withCode(page)
  await playShareMenu(page, "takes it")
  await page.goto("/receive")

  await button(page, "مشاركة رمزي").tap()

  await expect.poll(() => shared(page)).toHaveLength(2)
  const [name, picture] = await shared(page)
  expect(name).toBe("payzo-code.png")
  expect(readCode(Buffer.from(picture!, "base64"))).toBe(SOME_CODE)
  await expect(page.getByRole("alert")).toHaveCount(0)

  const other = await page.context().newPage()
  await withCode(other)
  await playShareMenu(other, "closes it")
  await other.goto("/receive")
  await button(other, "مشاركة رمزي").tap()
  await expect(button(other, "مشاركة رمزي")).toBeEnabled()
  await expect(other.getByRole("alert")).toHaveCount(0)
})

test("a tap before the picture is ready isn't lost", async ({ page }) => {
  await signUp(page)
  await withCode(page)
  await playShareMenu(page, "takes it")
  await page.addInitScript(() => {
    const isReady = new Promise<FontFace[]>((resolve) => {
      Object.assign(window, {
        lettersCome: () => {
          resolve([])
        },
      })
    })
    FontFaceSet.prototype.load = () => isReady
  })
  await page.goto("/receive")

  await button(page, "مشاركة رمزي").tap()
  await expect(button(page, "مشاركة رمزي")).toHaveAttribute("aria-busy")
  expect(await shared(page)).toEqual([])
  await page.evaluate(() => {
    ;(window as unknown as { lettersCome: () => void }).lettersCome()
  })

  await expect.poll(() => shared(page)).toHaveLength(2)
  await expect(button(page, "مشاركة رمزي")).toBeEnabled()
})

test("sharing that fails says so", async ({ page }) => {
  await signUp(page)
  await withCode(page)
  await playShareMenu(page, "fails")
  await page.goto("/receive")

  await button(page, "مشاركة رمزي").tap()

  await expect(page.getByRole("alert")).toHaveText(
    "تعذّرت مشاركة الصورة. حاول مرة أخرى.",
  )
})

test("a browser that can't share saves the picture instead", async ({
  page,
}) => {
  await signUp(page)
  await withCode(page)
  await page.addInitScript(() => {
    Object.assign(navigator, { canShare: undefined })
  })
  await page.goto("/receive")

  const saving = page.waitForEvent("download")
  await button(page, "حفظ صورة رمزي").tap()

  const saved = await saving
  expect(saved.suggestedFilename()).toBe("payzo-code.png")
  const chunks: Buffer[] = []
  for await (const chunk of await saved.createReadStream())
    chunks.push(chunk as Buffer)
  expect(readCode(Buffer.concat(chunks))).toBe(SOME_CODE)
})

/** Notes what the app does with the screen, in the browser's place. */
const playScreen = (page: Page) =>
  page.addInitScript(() => {
    const screen = { isKeptOn: 0 }
    Object.assign(window, { screenOf: screen })
    Object.defineProperty(navigator, "wakeLock", {
      value: {
        request: () => {
          screen.isKeptOn++
          return Promise.resolve({
            release: () => {
              screen.isKeptOn--
              return Promise.resolve()
            },
          })
        },
      },
    })
  })
const isKeptOn = (page: Page) =>
  page.evaluate(
    () =>
      (window as unknown as { screenOf: { isKeptOn: number } }).screenOf
        .isKeptOn,
  )

test("the screen stays on while my code shows, and not longer", async ({
  page,
}) => {
  await signUp(page)
  await withCode(page)
  await playScreen(page)
  await page.goto("/receive")
  await expect(code(page)).toBeVisible()
  await expect.poll(() => isKeptOn(page)).toBe(1)

  await page.getByRole("link", { name: "الحركات" }).tap()

  await expect(code(page)).toHaveCount(0)
  await expect.poll(() => isKeptOn(page)).toBe(0)
})

test("somebody at whose account no money can arrive is told so in place of a code", async ({
  page,
}) => {
  await signUp(page)
  await withCode(page)
  await page.goto("/receive")
  await expect(code(page)).toBeVisible()

  // It has changed since the app got the code.
  await page.route(MY_CODE, (route) =>
    route.fulfill({
      status: 409,
      contentType: "application/problem+json",
      json: { type: "/problems/no-receiving-account", title: "", status: 409 },
    }),
  )
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await page.getByRole("link", { name: "استلام" }).tap()

  await expect(page.getByText("لا يستطيع أحد أن يدفع لك الآن")).toBeVisible()
  await expect(code(page)).toHaveCount(0)
  await page.getByRole("link", { name: "اختر الحساب" }).tap()
  await expect(page).toHaveURL("/me")
})

test("whoever has no bank yet links one first", async ({ page }) => {
  await signUp(page)
  await page.goto("/receive")

  await expect(page.getByText("اربط حسابك أولاً")).toBeVisible()
  await expect(code(page)).toHaveCount(0)
})

withServer(
  "my code shows without a connection for as long as the app stays open",
  async ({ page, server }) => {
    await withCode(page)
    await page.goto(`${server.url}/receive`)
    await expect(code(page)).toBeVisible()
    await page.getByRole("link", { name: "ملفي" }).tap()
    await expect(title(page)).toHaveText("ملفي")

    await page.unroute(MY_CODE)
    server.reachable = false
    await page.getByRole("link", { name: "الرئيسية" }).tap()
    await page.goBack()
    await page.goBack()

    await expect(title(page)).toHaveText("استلام")
    await expect(code(page)).toBeVisible()
    // Nothing of it stays on the phone.
    const kept = await page.evaluate(async () => {
      const files = await Promise.all(
        (await caches.keys()).map(async (name) =>
          (await (await caches.open(name)).keys()).map(({ url }) => url),
        ),
      )
      return JSON.stringify([
        Object.entries(localStorage),
        Object.entries(sessionStorage),
        files,
      ])
    })
    expect(kept).not.toContain("qr-code")
    expect(kept).not.toContain(SOME_CODE)
  },
)

withServer(
  "without a connection the first time, my code says what helps, and comes by itself when that is back",
  async ({ page, server }) => {
    await withCode(page)
    await openAndKeep(page, server.url)
    await expect(page.getByRole("link", { name: "استلام" })).toBeVisible()
    server.reachable = false
    await page.unrouteAll() // an answer that the test plays would tell the app that it is online

    await page.getByRole("link", { name: "استلام" }).tap()
    await expect(
      page.getByRole("heading", { name: "يحتاج رمزك إلى الإنترنت أول مرة" }),
    ).toBeVisible()
    await expect(code(page)).toHaveCount(0)

    server.reachable = true
    await withCode(page)
    await page.evaluate(() => window.dispatchEvent(new Event("online")))
    await expect(code(page)).toBeVisible()
  },
)

test("the next person on this phone sees their own code, and never the one before", async ({
  page,
  browser,
}) => {
  test.slow() // two people with a bank
  const other = await somebodyElse(browser)
  const theirs = await codeOf(other.page)
  const { number } = await withBank(page)
  await page.getByRole("link", { name: "استلام" }).tap()
  await expect(code(page)).toBeVisible()
  const mine = await codeOf(page)
  expect(readCode(await pictureOf(code(page)))).toBe(mine)

  // They sign out in another tab, and somebody else signs in there. This tab hears of it.
  const answer = await page.request.delete("/api/v1/session")
  await expect(answer).toBeOK()
  await page.context().addCookies(await other.page.context().cookies())
  // From here on the server is slow with this question. Until it has answered, there is no code.
  let release = () => {}
  const isReleased = new Promise<void>((resolve) => {
    release = resolve
  })
  await page.route(MY_CODE, async (route) => {
    await isReleased
    await route.continue()
  })
  const asked = page.waitForRequest(MY_CODE)
  const tab = await page.context().newPage()
  await tab.goto("/")
  await tab.evaluate(() => {
    new BroadcastChannel("payzo.session").postMessage("changed")
  })

  await asked // for the new person, whose page is there by now, and stays without a code
  await expect(title(page)).toHaveText("استلام")
  await page.waitForTimeout(500)
  await expect(code(page)).toHaveCount(0)
  release()
  await expect(code(page)).toBeVisible()
  expect(readCode(await pictureOf(code(page)))).toBe(theirs)
  expect(number).not.toBe(other.number)
})

test("the lock takes my code away, and it comes back after the PIN", async ({
  page,
}) => {
  await page.clock.install()
  await signUp(page)
  await withCode(page)
  await playScreen(page)
  await page.goto("/receive")
  await expect(code(page)).toBeVisible()

  await waitUntilLocked(page)

  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
  await expect(page.locator("[data-part^=code]")).toHaveCount(0)
  await expect.poll(() => isKeptOn(page)).toBe(0)
  await tapPin(page)
  await expect(code(page)).toBeVisible()
})

test("money that somebody pays at my code opens its page there", async ({
  page,
  browser,
}) => {
  test.slow() // two people with a bank
  const payer = await somebodyElse(browser)
  const { number } = await withBank(page)
  await page.getByRole("link", { name: "استلام" }).tap()
  await expect(code(page)).toBeVisible()

  const id = await payQuietly(payer.page, `0${number}`, 75_000)

  await expect(page).toHaveURL(`/activity/${id}`, { timeout: 15_000 })
  await expect(title(page)).toHaveText(
    new RegExp(`^وصلتك من\\s*${payer.name}$`),
  )
  await expect(page.getByRole("main")).toContainText("+750")
  await expect(code(page)).toHaveCount(0)
  // The way back leads to the code, for the next one.
  await page.locator("header").getByRole("link").tap()
  await expect(code(page)).toBeVisible()
})
