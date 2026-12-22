import { mkdirSync, writeFileSync } from "node:fs"
import { dirname, resolve } from "node:path"
import { type Browser, chromium, type Page } from "@playwright/test"
import {
  type Drawing,
  mark,
  wordmarks,
} from "../../packages/ui/src/logo/drawing.ts"
import { colour, shape, svg, WHITE } from "./drawing.ts"
import { guidePictures } from "./guide.ts"

/*
 * Makes every file of the logo from its one drawing, web/packages/ui/src/logo/drawing.ts. Run it
 * with `pnpm brand` in web/ and commit the result. `pnpm test:gallery` fails when a file is old.
 */

const root = resolve(import.meta.dirname, "../../..")
const orange = colour("brand")
const ink = colour("on-brand").light

const alone = (drawing: Drawing, fill: string) =>
  svg(drawing.width, drawing.height, shape(drawing, fill))

/** The white mark on orange. The more units, the smaller the mark is. */
function appIcon(units: number, corner: number) {
  const space = (units - mark.width) / 2
  return svg(
    units,
    units,
    `<rect width="${units}" height="${units}" rx="${corner}" fill="${orange.light}"/>` +
      shape(mark, WHITE, `translate(${space} ${space})`),
  )
}

/** Each picture that needs pixels: its place, its size, and the drawing it is made from. */
const PIXELS = {
  // Android and desktop computers. The corners are ours.
  "public/icon-192.png": [192, appIcon(48, 11)],
  "public/icon-512.png": [512, appIcon(48, 11)],
  // Android cuts this one into its own shape. It may cut away everything outside a circle of 80%.
  "public/icon-maskable-512.png": [512, appIcon(54, 0)],
  // iPhones round the corners themselves.
  "src/icons/apple-touch-icon.png": [180, appIcon(48, 0)],
  // For browsers that can't show an SVG in a tab.
  "src/icons/favicon-32.png": [32, alone(mark, orange.light)],
} as const

/** Every file, by its place in the repository. */
export async function brandFiles(browser: Browser) {
  const files: Record<string, string | Buffer> = {
    "web/apps/payzo/src/icons/favicon.svg": alone(mark, orange.light),
    "web/apps/payzo/src/icons/app-icon.svg": appIcon(48, 11),
    "docs/brand/app-icon.svg": appIcon(48, 11),
  }
  const drawings = {
    mark,
    "wordmark-arabic": wordmarks.ar,
    "wordmark-latin": wordmarks.en,
  }
  for (const [name, drawing] of Object.entries(drawings)) {
    files[`docs/brand/${name}-orange.svg`] = alone(drawing, orange.light)
    files[`docs/brand/${name}-orange-on-dark.svg`] = alone(drawing, orange.dark)
    files[`docs/brand/${name}-black.svg`] = alone(drawing, ink)
    files[`docs/brand/${name}-white.svg`] = alone(drawing, WHITE)
  }
  for (const [name, picture] of Object.entries(guidePictures))
    files[`docs/brand/guide/${name}.svg`] = picture
  // One pixel for each point, also in the tests, whose browser is a phone.
  const page = await browser.newPage({ deviceScaleFactor: 1, isMobile: false })
  for (const [name, [size, picture]] of Object.entries(PIXELS))
    files[`web/apps/payzo/${name}`] = await pixels(page, size, picture)
  await page.close()
  return files
}

async function pixels(page: Page, size: number, picture: string) {
  await page.setViewportSize({ width: size, height: size })
  await page.setContent(
    `<style>body { margin: 0 } svg { display: block }</style>${picture}`,
  )
  return page.screenshot({ omitBackground: true })
}

if (import.meta.main) {
  const browser = await chromium.launch({
    executablePath: process.env.PLAYWRIGHT_CHROMIUM_PATH,
  })
  const files = await brandFiles(browser)
  await browser.close()
  for (const [name, content] of Object.entries(files)) {
    const path = resolve(root, name)
    mkdirSync(dirname(path), { recursive: true })
    writeFileSync(path, content)
    console.log(name)
  }
}
