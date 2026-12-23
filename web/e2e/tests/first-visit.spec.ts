import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import { expect, type Page, test as visitor } from "@playwright/test"
import { test as customer } from "../customer.ts"

const limits = JSON.parse(
  readFileSync(
    resolve(import.meta.dirname, "../../apps/payzo/.size-limit.json"),
    "utf8",
  ),
) as { name: string; limit: string }[]
/** In bytes. The file has them in kB. */
const limitOf = (what: RegExp) =>
  parseFloat(limits.find(({ name }) => what.test(name))!.limit) * 1000

/** Not part of the first screen. The last two come once it is done: see `firstScreenIsDone`. */
const AFTERWARDS = /^\/(api|telemetry)\/|\/(workbox-window|telemetry)[-.]/

async function measureFirstVisit(page: Page, whose: RegExp) {
  const requests: Promise<{ url: string; size: number }>[] = []
  page.on("requestfinished", (request) => {
    requests.push(
      request.sizes().then(({ responseBodySize }) => ({
        url: new URL(request.url()).pathname,
        size: responseBodySize,
      })),
    )
  })
  await page.goto("/")
  await page.getByRole("heading", { level: 1 }).waitFor()
  await page.evaluate(() => document.fonts.ready)
  await page.waitForLoadState("networkidle") // the pictures come last

  const files = (await Promise.all(requests)).filter(
    ({ url }) => !AFTERWARDS.test(url),
  )
  const total = (kind: "font" | "picture" | "code") =>
    files
      .filter(({ url }) => kindOf(url) === kind)
      .reduce((sum, { size }) => sum + size, 0)
  const all = JSON.stringify(files)
  expect(files.length).toBeGreaterThan(5)
  expect(total("code"), all).toBeGreaterThan(50_000)
  expect(total("code"), all).toBeLessThan(limitOf(whose))
  expect(total("font"), all).toBeGreaterThan(10_000)
  expect(total("font"), all).toBeLessThan(limitOf(/fonts of the first screen/i))
  return { pictures: total("picture"), all }
}

const kindOf = (url: string) =>
  url.endsWith(".woff2")
    ? "font"
    : /\.(avif|webp)$/.test(url)
      ? "picture"
      : "code"

visitor(
  "a visitor's first visit downloads no more than the limits that `pnpm size` checks",
  async ({ page }) => {
    const { pictures, all } = await measureFirstVisit(
      page,
      /code of a visitor's first screen/,
    )
    // One theme of the logo, and the money around it.
    expect(pictures, all).toBeGreaterThan(20_000)
    expect(pictures, all).toBeLessThan(
      limitOf(/^pictures of a visitor's first screen/i),
    )
  },
)

customer(
  "and neither does the first visit of somebody who is signed in",
  async ({ page }) => {
    const { pictures, all } = await measureFirstVisit(
      page,
      /code of a customer's first screen/,
    )
    // One theme of the logo, and not both.
    expect(pictures, all).toBeGreaterThan(5_000)
    expect(pictures, all).toBeLessThan(
      limitOf(/^pictures of a customer's first screen/i),
    )
  },
)
