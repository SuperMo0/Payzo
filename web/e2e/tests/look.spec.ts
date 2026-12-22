import { expect, type Page } from "@playwright/test"
import { test } from "../customer.ts"

const LIGHT_BLUE = "rgb(211, 222, 255)"
const NIGHT_BLUE = "rgb(20, 27, 77)"

// Some tests here keep a file from arriving. Playwright can't do that to a file which the service worker
// has already kept.
test.use({ serviceWorkers: "block" })

/** Opens the app as if these settings were left on the phone earlier. */
const remember = (page: Page, settings: string) =>
  page.addInitScript((value) => {
    localStorage.setItem("payzo.preferences", value)
  }, settings)

/** The typefaces that the letters on screen really come from. */
async function typefaces(page: Page) {
  await page.evaluate(() => document.fonts.ready)
  const browser = await page.context().newCDPSession(page)
  await browser.send("DOM.enable")
  await browser.send("CSS.enable")
  const { root } = await browser.send("DOM.getDocument")
  const { nodeIds } = await browser.send("DOM.querySelectorAll", {
    nodeId: root.nodeId,
    selector: "body *",
  })
  const found = new Set<string>()
  for (const nodeId of nodeIds) {
    const { fonts } = await browser.send("CSS.getPlatformFontsForNode", {
      nodeId,
    })
    for (const { familyName, isCustomFont } of fonts)
      found.add(isCustomFont ? "ours" : familyName)
  }
  return [...found]
}

const choose = (page: Page, name: string) => page.getByLabel(name).check()

test("language, digits and theme are chosen in Me, and remembered", async ({
  page,
}) => {
  await page.goto("/me")
  await expect(page.getByLabel("العربية")).toBeChecked()
  await expect(page.getByText("مثال")).toHaveText(/1,250\.50/)

  await choose(page, "English")
  await expect(page.getByRole("heading", { name: "Me" })).toBeVisible()
  await choose(page, "Arabic ١٢٣")
  await expect(page.getByText("Example")).toHaveText(/١٬٢٥٠٫٥٠.* lira/)
  await choose(page, "Dark")
  await expect(page.locator("body")).toHaveCSS("background-color", NIGHT_BLUE)

  await page.reload()

  const html = page.locator("html")
  await expect(html).toHaveAttribute("lang", "en")
  await expect(html).toHaveCSS("direction", "ltr")
  await expect(page.locator("body")).toHaveCSS("background-color", NIGHT_BLUE)
  await expect(page.getByLabel("Arabic ١٢٣")).toBeChecked()

  // The server says hello in the new language too.
  await page.getByRole("link", { name: "Home" }).tap()
  await expect(
    page.getByRole("heading", { name: "Welcome to Payzo" }),
  ).toBeVisible()
})

test("the message from the server changes with the language", async ({
  page,
}) => {
  await page.goto("/")
  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible()

  await page.getByRole("link", { name: "ملفي" }).tap()
  await choose(page, "English")
  await page.getByRole("link", { name: "Home" }).tap()

  await expect(
    page.getByRole("heading", { name: "Welcome to Payzo" }),
  ).toBeVisible()
})

test("a phone number stays on one line, also with the largest text on a narrow phone", async ({
  page,
}) => {
  await page.setViewportSize({ width: 320, height: 640 })
  await page.goto("/me")
  await page.evaluate(() => {
    document.documentElement.style.fontSize = "200%"
  })

  const number = page.getByRole("img", { name: "رقم ينتهي" })
  await expect(number).toBeVisible()
  // Each part that keeps its direction has a box of its own, also on one line.
  const lines = await number.evaluate(
    (element) =>
      new Set([...element.getClientRects()].map(({ top }) => Math.round(top)))
        .size,
  )
  expect(lines).toBe(1)
})

test("the theme follows the phone until the person chooses one", async ({
  page,
}) => {
  const body = page.locator("body")
  await page.emulateMedia({ colorScheme: "dark" })
  await page.goto("/me")
  await expect(body).toHaveCSS("background-color", NIGHT_BLUE)
  await page.emulateMedia({ colorScheme: "light" })
  await expect(body).toHaveCSS("background-color", LIGHT_BLUE)

  await choose(page, "داكن")
  await expect(body).toHaveCSS("background-color", NIGHT_BLUE)
  await choose(page, "فاتح")
  await page.emulateMedia({ colorScheme: "dark" })
  await expect(body).toHaveCSS("background-color", LIGHT_BLUE)
})

test("of settings that make no sense, only the good part is used", async ({
  page,
}) => {
  await remember(page, '{"language":"xx","digits":7,"theme":"dark"}')
  await page.goto("/me")

  await expect(page.getByLabel("العربية")).toBeChecked()
  await expect(page.getByLabel("غربية 123")).toBeChecked()
  await expect(page.getByLabel("داكن")).toBeChecked()
})

test("settings that can't be read at all don't stop the app", async ({
  page,
}) => {
  await remember(page, "{nonsense")
  await page.goto("/me")

  await expect(page.getByLabel("العربية")).toBeChecked()
  await expect(page.getByLabel("مثل الهاتف")).toBeChecked()
})

test("the look is right before the app itself has arrived", async ({
  page,
}) => {
  await remember(page, '{"language":"en","theme":"dark"}')
  await page.route("**/assets/index-*.js", (route) => route.abort())
  await page.goto("/")

  await expect(page.locator("#root")).toBeEmpty()
  const html = page.locator("html")
  await expect(html).toHaveAttribute("lang", "en")
  await expect(html).toHaveCSS("direction", "ltr")
  await expect(page.locator("body")).toHaveCSS("background-color", NIGHT_BLUE)
  // The bar around the page, and the page while its styles are on their way.
  await expect(page.locator("meta[name=color-scheme]")).toHaveAttribute(
    "content",
    "dark",
  )
  await expect(
    page.locator("meta[name=theme-color][media=all]"),
  ).toHaveAttribute("content", "#141b4d")
})

test("when the English words can't be fetched, the app stays in Arabic and says so", async ({
  page,
}) => {
  await page.route("**/assets/en-*.js", (route) => route.abort())
  await page.goto("/me")
  await page.getByLabel("English").tap()

  await expect(page.getByRole("alert")).toContainText("تعذّر تغيير اللغة")
  await expect(page.getByLabel("العربية")).toBeChecked()
  await expect(page.locator("html")).toHaveAttribute("lang", "ar")
})

test("on a slow connection, the last language tapped wins", async ({
  page,
}) => {
  let deliver = () => {}
  const delayed = new Promise<void>((resolve) => (deliver = resolve))
  await page.route("**/assets/en-*.js", async (route) => {
    await delayed
    await route.continue()
  })
  await page.goto("/me")

  const asked = page.waitForRequest("**/assets/en-*.js")
  await page.getByLabel("English").tap()
  await asked
  await page.getByLabel("العربية").tap()
  const arrived = page.waitForResponse("**/assets/en-*.js")
  deliver()
  await (await arrived).finished()
  await page.getByLabel("داكن").tap() // something that shows the app has moved on

  await expect(page.getByLabel("داكن")).toBeChecked()
  await expect(page.getByLabel("العربية")).toBeChecked()
  await expect(page.locator("html")).toHaveAttribute("lang", "ar")
})

test("somebody who chose English still gets the app when the words don't arrive", async ({
  page,
}) => {
  await remember(page, '{"language":"en"}')
  await page.route("**/assets/en-*.js", (route) => route.abort())
  await page.goto("/")

  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible()
  await expect(page.locator("html")).toHaveCSS("direction", "rtl")
})

test("when the English words never arrive, the app goes on in Arabic", async ({
  page,
}) => {
  await remember(page, '{"language":"en"}')
  await page.route("**/assets/en-*.js", () => undefined) // no answer at all
  await page.goto("/", { waitUntil: "commit" })

  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible({ timeout: 10_000 })
})

test("English is still remembered after a visit without its words", async ({
  page,
}) => {
  await page.goto("/me")
  await choose(page, "English")
  await expect(page.getByRole("heading", { name: "Me" })).toBeVisible()

  await page.route("**/assets/en-*.js", (route) => route.abort())
  await page.reload()
  await choose(page, "داكن")
  await page.unroute("**/assets/en-*.js")
  await page.reload()

  await expect(page.getByRole("heading", { name: "Me" })).toBeVisible()
  await expect(page.getByLabel("Dark")).toBeChecked()
})

test("every letter is ours, also the name of the other language", async ({
  page,
}) => {
  for (const settings of ['{"language":"ar"}', '{"language":"en"}']) {
    await page.goto("/me")
    await page.evaluate((value) => {
      localStorage.setItem("payzo.preferences", value)
    }, settings)
    await page.reload()
    await expect(page.getByLabel("English")).toBeVisible()
    await expect(page.getByLabel("العربية")).toBeVisible()
    expect(await typefaces(page), settings).toEqual(["ours"])
  }
})
