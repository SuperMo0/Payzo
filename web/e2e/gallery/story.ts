import type { Page } from "@playwright/test"

type Look = {
  language?: "ar" | "en"
  theme?: "light" | "dark"
  digits?: "western" | "arabic"
}

/** Opens one story of the gallery, the way it looks on a phone. */
export async function openStory(
  page: Page,
  id: string,
  { language = "ar", theme = "light", digits = "western" }: Look = {},
) {
  // The gallery's own accessibility panel would get in the way of the check in the tests.
  const globals = `language:${language};theme:${theme};digits:${digits};a11y.manual:!true`
  await page.goto(`/iframe.html?viewMode=story&id=${id}&globals=${globals}`)
  await page.locator("[data-ready]").waitFor({ state: "attached" })
  await page.evaluate(() => document.fonts.ready)
}
