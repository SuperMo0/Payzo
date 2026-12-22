import AxeBuilder from "@axe-core/playwright"
import { expect, type Page } from "@playwright/test"

/** The looks every screen and component is checked in. */
export const LOOKS = [
  { language: "ar", theme: "light" },
  { language: "ar", theme: "dark" },
  { language: "en", theme: "light" },
  { language: "en", theme: "dark" },
] as const

/**
 * Every screen for a customer, also the one for an address that leads nowhere. The steps of the sign-in
 * are in `throughSignIn`.
 */
export const SCREENS = [
  "/",
  "/pay",
  "/scan",
  "/activity",
  "/me",
  "/me/face-id",
  "/me/pin",
  "/link",
  "/bank-link/test-banks",
  "/an-old-link",
]

/** Checks what is on screen now against WCAG 2.2, levels A and AA, as far as a program can. */
export async function expectAccessible(page: Page) {
  // The tabs lie over the end of a long screen, and axe can't judge the words under them. So here the
  // phone is as high as the screen. Some of it, such as the logo, grows with the phone, up to a limit.
  const { width, height } = page.viewportSize()!
  const lengthOfScreen = () =>
    page.evaluate(() => document.documentElement.scrollHeight)
  let phone = height
  for (
    let screen = await lengthOfScreen();
    screen > phone;
    screen = await lengthOfScreen()
  ) {
    phone = screen
    await page.setViewportSize({ width, height: phone })
  }
  await expectNoViolations(page)
  await page.setViewportSize({ width, height })
}

async function expectNoViolations(page: Page) {
  // axe skips the contrast of icon fonts, which it knows by words narrower than their letters one by
  // one. Words in Arabic are, because their letters join. Here every letter gets the same width.
  await page.evaluate(() => {
    CanvasRenderingContext2D.prototype.measureText = (text) =>
      ({ width: 30 * text.length }) as TextMetrics
    // Nor does it judge words on a gradient. Ours goes from `glow` to `paper`, and contrast.test.ts has
    // both, with all the words that stand on them. Here they stand on `paper` alone.
    document.body.style.backgroundImage = "none"
  })
  const { violations, passes, incomplete } = await new AxeBuilder({ page })
    .options({ rules: { "target-size": { enabled: true } } })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
    .analyze()
  const found = violations.map(({ id, help, nodes }) => ({
    id,
    help,
    where: nodes.map(({ html, failureSummary }) => [html, failureSummary]),
  }))
  expect(found).toEqual([])

  const checked = passes
    .filter(({ id }) => id === "color-contrast")
    .flatMap(({ nodes }) => nodes.map(({ target }) => target.join(" ")))
  expect(
    await wordsLeftOut(page, checked),
    `the contrast of these words wasn't checked: ${JSON.stringify(incomplete)}`,
  ).toEqual([])
}

/** Checks that orange marks one thing on the screen, and no more. Scan and the logo always have it. */
export async function expectOneSignal(page: Page) {
  const orange = await page
    .getByRole("main")
    .locator("*")
    .evaluateAll((elements) =>
      elements
        .filter(
          (element) =>
            getComputedStyle(element).backgroundColor === "rgb(242, 106, 33)",
        )
        .map((element) => element.textContent),
    )
  expect(orange.length, orange.join()).toBeLessThanOrEqual(1)
}

/** Checks that whoever uses a keyboard sees where they are, also at the edges of the screen. */
export async function expectFocusInSight(page: Page) {
  await page.getByRole("main").focus()
  // Of a group of choices, the keyboard stops only at the one that is chosen.
  const places = await page
    .locator("a, button, input:not([type=radio]), input:checked")
    .count()
  expect(places).toBeGreaterThan(0)
  for (let place = 0; place < places; place++) {
    await page.keyboard.press("Tab")
    const covered = await page.evaluate(() => {
      const element = document.activeElement!
      const { left, top, width, height } = element.getBoundingClientRect()
      const seen = document.elementFromPoint(left + width / 2, top + height / 2)
      return element.contains(seen) ? null : element.outerHTML
    })
    expect(covered).toBeNull()
  }
}

/**
 * The words on screen that aren't in one of these elements. What is disabled may be faint, and words
 * for a screen reader alone have no colours to judge.
 */
const wordsLeftOut = (page: Page, checked: string[]) =>
  page.evaluate((selectors) => {
    const elements = new Set(selectors.map((it) => document.querySelector(it)))
    const words: string[] = []
    const walker = document.createTreeWalker(document.body, 4) // text only
    for (let text = walker.nextNode(); text; text = walker.nextNode()) {
      const element = text.parentElement!
      const { width, height } = element.getBoundingClientRect()
      if (
        Math.max(width, height) > 1 &&
        /\p{Letter}/u.test(text.textContent!) &&
        element.checkVisibility() &&
        !element.closest(
          "script, style, [aria-hidden=true], [aria-disabled=true], :disabled",
        ) &&
        !elements.has(element)
      )
        words.push(text.textContent!)
    }
    return words
  }, checked)

/**
 * Checks that nothing sticks out of the page, or out of the card, button or other box around it. Also
 * on a very narrow phone (WCAG 1.4.10), and with text twice as large (WCAG 1.4.4).
 */
export async function expectFits(page: Page) {
  const { width, height } = page.viewportSize()!
  for (const screen of [width, 320]) {
    await page.setViewportSize({ width: screen, height })
    for (const textSize of ["100%", "200%"]) {
      expect(
        await sticksOut(page, textSize),
        `${screen} px wide, with text at ${textSize}`,
      ).toEqual([])
    }
  }
  await page.setViewportSize({ width, height })
}

const sticksOut = (page: Page, textSize: string) =>
  page.evaluate((size) => {
    const { style, clientWidth } = document.documentElement
    style.fontSize = size
    const found = Array.from(document.body.querySelectorAll("*")).filter(
      (element) => {
        const { left, right, width } = element.getBoundingClientRect()
        if (width > 1 && (left < -1 || right > clientWidth + 1)) return true

        // A box that people can see. What it hides on purpose, such as the end of a long name,
        // doesn't stick out.
        const { backgroundColor, borderWidth, overflowX } =
          getComputedStyle(element)
        const isBox =
          backgroundColor !== "rgba(0, 0, 0, 0)" || borderWidth !== "0px"
        return (
          isBox &&
          overflowX !== "hidden" &&
          element.scrollWidth > element.clientWidth + 1
        )
      },
    )
    style.fontSize = ""
    return found.map((element) => element.outerHTML.slice(0, 200))
  }, textSize)
