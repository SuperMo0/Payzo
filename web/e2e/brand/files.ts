import { mkdirSync, writeFileSync } from "node:fs"
import { dirname, resolve } from "node:path"
import { type Browser, chromium, type Page } from "@playwright/test"
import {
  type Drawing,
  mark,
  wordmarks,
} from "../../packages/ui/src/logo/drawing.ts"
import { type Colours, colour, shape, svg, WHITE } from "./drawing.ts"
import { guidePictures } from "./guide.ts"

/*
 * Makes every flat file of the logo from its one drawing, web/packages/ui/src/logo/drawing.ts. Run it
 * with `pnpm brand` in web/ and commit the result. `pnpm test:gallery` fails when a file is old.
 */

const root = resolve(import.meta.dirname, "../../..")
const orange = colour("brand").light
const ink = colour("ink")

/** What the logo looks like, by the name of the file. */
const LOOKS: Record<string, Colours> = {
  "on-light": [ink.light, orange],
  "on-dark": [ink.dark, orange],
  "one-colour-dark": [ink.light, ink.light],
  "one-colour-white": [WHITE, WHITE],
}

const alone = (drawing: Drawing, colours: Colours) =>
  svg(drawing.width, drawing.height, shape(drawing, colours))

/** The mark on orange, with a light dot. The more units, the smaller the mark is. */
function appIcon(units: number, corner: number) {
  const space = (units - mark.width) / 2
  return svg(
    units,
    units,
    `<rect width="${units}" height="${units}" rx="${corner}" fill="${orange}"/>` +
      shape(
        mark,
        [colour("on-brand").light, colour("receipt").light],
        `translate(${space} ${space})`,
      ),
  )
}

/** The mark alone, in one colour. Android paints it into a small circle beside a notification, and takes only its shape. */
const badge = svg(120, 120, shape(mark, [WHITE, WHITE], "translate(10 10)"))

const rounded = appIcon(160, 37)
/** The mark is larger here, because a tab has only 16 pixels. The orange shows it on light and dark tabs. */
const inTab = appIcon(132, 30)

/** Each picture that needs pixels: its place, its size, and the drawing it is made from. */
const PIXELS = {
  // Android and desktop computers. The corners are ours.
  "public/icon-192.png": [192, rounded],
  "public/icon-512.png": [512, rounded],
  // Android cuts this one into its own shape. It may cut away everything outside a circle of 80%.
  "public/icon-maskable-512.png": [512, appIcon(180, 0)],
  "public/badge-96.png": [96, badge],
  // iPhones round the corners themselves.
  "src/icons/apple-touch-icon.png": [180, appIcon(160, 0)],
  // For browsers that can't show an SVG in a tab.
  "src/icons/favicon-32.png": [32, inTab],
} as const

/** Every file, by its place in the repository. */
export async function brandFiles(browser: Browser) {
  const files: Record<string, string | Buffer> = {
    "web/apps/payzo/src/icons/favicon.svg": inTab,
    "web/apps/payzo/src/icons/app-icon.svg": rounded,
    "docs/brand/app-icon.svg": rounded,
  }
  const drawings = {
    mark,
    "wordmark-arabic": wordmarks.ar,
    "wordmark-latin": wordmarks.en,
  }
  for (const [name, drawing] of Object.entries(drawings))
    for (const [look, colours] of Object.entries(LOOKS))
      files[`docs/brand/${name}-${look}.svg`] = alone(drawing, colours)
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
