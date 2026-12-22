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

  const files = (await Promise.all(requests)).filter(
    ({ url }) => !AFTERWARDS.test(url),
  )
  const total = (isFont: boolean) =>
    files
      .filter(({ url }) => url.endsWith(".woff2") === isFont)
      .reduce((sum, { size }) => sum + size, 0)
  expect(files.length).toBeGreaterThan(5)
  expect(total(false), JSON.stringify(files)).toBeGreaterThan(50_000)
  expect(total(false), JSON.stringify(files)).toBeLessThan(limitOf(whose))
  expect(total(true), JSON.stringify(files)).toBeLessThan(
    limitOf(/fonts of the first screen/i),
  )
}

visitor(
  "a visitor's first visit downloads no more than the limits that `pnpm size` checks",
  ({ page }) => measureFirstVisit(page, /visitor's first screen/),
)

customer(
  "and neither does the first visit of somebody who is signed in",
  ({ page }) => measureFirstVisit(page, /customer's first screen/),
)
