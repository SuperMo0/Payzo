import AxeBuilder from "@axe-core/playwright"
import { expect, type Page } from "@playwright/test"

/** The looks every screen and component is checked in. */
export const LOOKS = [
  { language: "ar", theme: "light" },
  { language: "ar", theme: "dark" },
  { language: "en", theme: "light" },
  { language: "en", theme: "dark" },
] as const

/** Checks what is on screen now against WCAG 2.2, levels A and AA, as far as a program can. */
export async function expectAccessible(page: Page) {
  const { violations } = await new AxeBuilder({ page })
    .options({ rules: { "target-size": { enabled: true } } })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
    .analyze()
  const found = violations.map(({ id, help, nodes }) => ({
    id,
    help,
    where: nodes.map(({ html, failureSummary }) => [html, failureSummary]),
  }))
  expect(found).toEqual([])
}

/** Checks that nothing sticks out at the side, also with text twice as large (WCAG 1.4.4). */
export async function expectFits(page: Page) {
  for (const textSize of ["100%", "200%"]) {
    const sticksOut = await page.evaluate((size) => {
      const { style, clientWidth } = document.documentElement
      style.fontSize = size
      const outside = Array.from(document.body.querySelectorAll("*")).filter(
        (element) => {
          const { left, right, width } = element.getBoundingClientRect()
          return width > 1 && (left < -1 || right > clientWidth + 1)
        },
      )
      style.fontSize = ""
      return outside.map((element) => element.outerHTML.slice(0, 200))
    }, textSize)
    expect(sticksOut, `with text at ${textSize}`).toEqual([])
  }
}
