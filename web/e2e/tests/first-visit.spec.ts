import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import { expect, test } from "@playwright/test"

const { limits } = JSON.parse(
  readFileSync(
    resolve(import.meta.dirname, "../../apps/payzo/first-screen.json"),
    "utf8",
  ),
) as { limits: { code: number; fonts: number } }

test("a first visit downloads no more than the limits that `pnpm size` checks", async ({
  page,
}) => {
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
    ({ url }) => !/^\/(api|telemetry)\//.test(url),
  )
  const total = (isFont: boolean) =>
    files
      .filter(({ url }) => url.endsWith(".woff2") === isFont)
      .reduce((sum, { size }) => sum + size, 0)
  expect(files.length).toBeGreaterThan(5)
  expect(total(false), JSON.stringify(files)).toBeGreaterThan(50_000)
  expect(total(false), JSON.stringify(files)).toBeLessThan(limits.code)
  expect(total(true), JSON.stringify(files)).toBeLessThan(limits.fonts)
})
