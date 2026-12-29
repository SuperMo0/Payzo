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

/**
 * Not part of the first screen. The last four come once it is done: see `firstScreenIsDone`. That about notifications has nothing
 * that anybody sees there, and `main.tsx` fetches it only for somebody who is signed in. That about releases keeps the app on the phone.
 */
const AFTERWARDS =
  /^\/(api|telemetry)\/|\/(workbox-window|telemetry|notifications|releases)[-.]/

async function measureFirstVisit(page: Page, whose: RegExp) {
  const requests: Promise<{ url: string; size: number; at: number }>[] = []
  page.on("requestfinished", (request) => {
    requests.push(
      request.sizes().then(({ responseBodySize }) => ({
        url: new URL(request.url()).pathname,
        size: responseBodySize,
        at: request.timing().startTime,
      })),
    )
  })
  await page.goto("/")
  await page.getByRole("heading", { level: 1 }).waitFor()
  await page.evaluate(() => document.fonts.ready)
  await page.waitForLoadState("networkidle") // the pictures come last

  const everything = await Promise.all(requests)
  const files = everything.filter(({ url }) => !AFTERWARDS.test(url))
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
  /** Whether this file came after all code of the first screen. Undefined if it didn't come at all. */
  const cameLast = (name: string) => {
    const late = everything.find(({ url }) =>
      url.startsWith(`/assets/${name}-`),
    )
    return (
      late &&
      files.every(({ url, at }) => kindOf(url) !== "code" || at < late.at)
    )
  }
  return { pictures: total("picture"), all, cameLast }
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
    const { pictures, all, cameLast } = await measureFirstVisit(
      page,
      /code of a visitor's first screen/,
    )
    expect(cameLast("releases"), all).toBe(true)
    expect(cameLast("notifications"), all).toBeUndefined() // nobody is signed in who could get any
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
    const { pictures, all, cameLast } = await measureFirstVisit(
      page,
      /code of a customer's first screen/,
    )
    expect(cameLast("releases"), all).toBe(true)
    expect(cameLast("notifications"), all).toBe(true)
    // One theme of the logo, and not both.
    expect(pictures, all).toBeGreaterThan(5_000)
    expect(pictures, all).toBeLessThan(
      limitOf(/^pictures of a customer's first screen/i),
    )
  },
)
