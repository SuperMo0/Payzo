import AxeBuilder from "@axe-core/playwright"
import { expect, type Page } from "@playwright/test"
import { contrast, SHAPE } from "../packages/ui/tests/contrast.ts"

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
  "/pay/phone", // the steps after it, and the page of a payment, are in payments.spec.ts
  "/scan",
  "/receive",
  "/activity",
  "/me",
  "/me/account/01938f00-0000-7000-8000-000000000001", // nobody has it. The others are in accounts.spec.ts
  "/me/face-id",
  "/me/pin",
  "/me/notifications", // with an email address: see receipts.spec.ts
  "/link",
  "/bank-link/test-banks",
  "/an-old-link",
]

/** Checks what is on screen now against WCAG 2.2, levels A and AA, as far as a program can. */
export async function expectAccessible(page: Page) {
  // The tabs lie over the end of a long screen, and axe can't judge the words under them. So here the
  // phone is as high as the screen. The logo and the keys grow with the phone, up to a limit, so the screen
  // is measured again until nothing grows any more.
  const { width, height } = page.viewportSize()!
  let phone = 0
  for (let screen = height; screen > phone;) {
    phone = screen
    await page.setViewportSize({ width, height: phone })
    screen = await page.evaluate(() => document.documentElement.scrollHeight)
  }
  await expectNoViolations(page)
  await page.setViewportSize({ width, height })
  expect(await wordsLeftUnsaid(page), "keys in place of words").toEqual([])
}

/** A key such as "pay.whom.title" on screen or in a screen reader: its words didn't come with this screen. */
const wordsLeftUnsaid = (page: Page) =>
  page.evaluate(() =>
    (
      document.body.innerText +
      [...document.querySelectorAll("[aria-label]")]
        .map(({ ariaLabel }) => `\n${ariaLabel}`)
        .join("")
    )
      .split("\n")
      .filter((line) => /^[a-z][A-Za-z]*(\.[\w-]+)+$/.test(line.trim())),
  )

async function expectNoViolations(page: Page) {
  // axe skips the contrast of icon fonts, which it knows by words narrower than their letters one by
  // one. Words in Arabic are, because their letters join. Here every letter gets the same width.
  await page.evaluate(() => {
    CanvasRenderingContext2D.prototype.measureText = (text) =>
      ({ width: 30 * text.length }) as TextMetrics
    // Nor does it judge words on a gradient. Ours goes from `glow` to `paper`, and contrast.test.ts has
    // both, with all the words that stand on them. Here they stand on `paper` alone.
    document.body.style.backgroundImage = "none"
    // And it judges a word that is still fading in by how pale it is at that moment. So everything that is on its way
    // arrives now. What moves without an end, such as the waiting dots, can't.
    for (const one of document.getAnimations())
      if (one.effect?.getComputedTiming().endTime !== Infinity) one.finish()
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

/**
 * Checks that whoever uses a keyboard sees where they are, also at the edges of the screen: nothing covers
 * the place, and the ring around it has another colour than what it touches (WCAG 2.4.7 and 1.4.11).
 */
export async function expectFocusInSight(page: Page) {
  await page.getByRole("main").focus()
  // Of a group of choices, the keyboard stops only at the one that is chosen.
  const places = await page
    .locator(
      "a:not([tabindex='-1']), button, input:not([type=radio]), input:checked",
    )
    .count()
  expect(places).toBeGreaterThan(0)
  const unseen: string[] = []
  for (let place = 0; place < places; place++) {
    await page.keyboard.press("Tab")
    const { element, covered, ring, touches } = await page.evaluate(focused)
    const faint = touches.some((it) => contrast(hex(ring), hex(it)) < SHAPE)
    if (covered) unseen.push(`covered: ${element}`)
    if (faint)
      unseen.push(`no ring in ${ring} on ${touches.join()}: ${element}`)
  }
  expect(unseen).toEqual([])
}

/** Runs in the page. What has the focus, and which colours meet at the ring around it. */
function focused() {
  const element = document.activeElement!
  const { left, top, width, height } = element.getBoundingClientRect()
  const seen = document.elementFromPoint(left + width / 2, top + height / 2)

  const groundOf = (start: Element | null) => {
    for (let it = start; it; it = it.parentElement) {
      const { backgroundColor } = getComputedStyle(it)
      if (backgroundColor !== "rgba(0, 0, 0, 0)") return backgroundColor
    }
    throw new Error("Nothing has a colour here")
  }
  // A choice can't be seen itself: the words around it have its ring. That of Scan goes around its ball.
  const ringed =
    element.closest("label") ?? element.querySelector("[data-ring]") ?? element
  const { outlineStyle, outlineColor, outlineOffset } = getComputedStyle(ringed)
  const gap = parseFloat(outlineOffset)
  const inside = groundOf(ringed)
  const outside = groundOf(ringed.parentElement)
  return {
    element: element.outerHTML.slice(0, 200),
    covered: !element.contains(seen),
    // Without a ring there is only what is around the place already.
    ring: outlineStyle === "none" ? outside : outlineColor,
    touches: [...(gap <= 0 ? [inside] : []), ...(gap >= 0 ? [outside] : [])],
  }
}

/** "rgb(242, 106, 33)" as "#f26a21". */
const hex = (rgb: string) =>
  `#${rgb
    .match(/[\d.]+/g)!
    .map((it) => Number(it).toString(16).padStart(2, "0"))
    .join("")}`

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
        element.checkVisibility({ visibilityProperty: true }) &&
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
 * Checks that nothing sticks out of the page, or out of the card, button or other box around it, and that no box
 * lies on the words before it. Also on a very narrow phone (WCAG 1.4.10), and with text twice as large (WCAG 1.4.4).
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
    /** Words that nobody sees, and the bar with what lies above it: people scroll, and that covers nothing any more. */
    const isLeftOut = (element: Element) =>
      element.closest("nav, [data-stage], .sticky, .sr-only") !== null
    /** A dialog lies over the whole page on purpose. So only what is in the same one can cover something. */
    const layerOf = (element: Element | null): Element | null =>
      !element || getComputedStyle(element).position === "fixed"
        ? element
        : layerOf(element.parentElement)
    /** The lines of words that have such a box on them. */
    const covered = (boxes: Element[]) => {
      const lines: string[] = []
      const walker = document.createTreeWalker(document.body, 4) // text only
      for (let text = walker.nextNode(); text; text = walker.nextNode()) {
        const element = text.parentElement!
        if (
          isLeftOut(element) ||
          !element.checkVisibility({ visibilityProperty: true })
        )
          continue
        const range = document.createRange()
        range.selectNodeContents(text)
        for (const line of range.getClientRects()) {
          const box = boxes.find((it) => {
            const {
              left,
              right,
              top: from,
              bottom: to,
            } = it.getBoundingClientRect()
            return (
              line.width > 1 &&
              left < line.right - 1 &&
              right > line.left + 1 &&
              from < line.bottom - 1 &&
              to > line.top + 1 &&
              !it.contains(element) &&
              layerOf(it) === layerOf(element) &&
              // Later in the page, so it lies above.
              (element.compareDocumentPosition(it) & 4) !== 0
            )
          })
          if (box) lines.push(`"${text.textContent}" is under ${box.outerHTML}`)
        }
      }
      return lines
    }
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
    const boxes = Array.from(document.body.querySelectorAll("*")).filter(
      (element) =>
        !isLeftOut(element) &&
        getComputedStyle(element).backgroundColor !== "rgba(0, 0, 0, 0)" &&
        element.checkVisibility(),
    )
    const problems = [...found.map((it) => it.outerHTML), ...covered(boxes)]
    style.fontSize = ""
    return problems.map((problem) => problem.slice(0, 200))
  }, textSize)
