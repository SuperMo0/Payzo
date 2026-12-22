import { readdirSync, readFileSync } from "node:fs"
import { resolve } from "node:path"
import { expect, type Page, test } from "@playwright/test"
import { colour } from "../brand/drawing.ts"
import { brandFiles } from "../brand/files.ts"

const root = resolve(import.meta.dirname, "../../..")
const read = (name: string) => readFileSync(resolve(root, name))

test("every file of the logo is made from its one drawing", async ({
  page,
  browser,
}) => {
  const files = await brandFiles(browser)

  for (const [name, made] of Object.entries(files)) {
    const [committed, why] = [read(name), `${name} is old: run pnpm brand`]
    if (typeof made === "string") expect(committed.toString(), why).toBe(made)
    else expect(await differentPixels(page, committed, made), why).toBe(0)
  }

  // Nothing is left over from an older drawing.
  const inFolders = [
    "docs/brand",
    "docs/brand/guide",
    "web/apps/payzo/public",
    "web/apps/payzo/src/icons",
  ].flatMap((folder) =>
    readdirSync(resolve(root, folder)).map((it) => `${folder}/${it}`),
  )
  expect(inFolders.filter((it) => /\.(svg|png)$/.test(it)).sort()).toEqual(
    Object.keys(files).sort(),
  )
})

test("the brand guide names the colours the app uses", () => {
  const rows = read("docs/brand/README.md")
    .toString()
    .matchAll(/^\| `([a-z-]+)` \| `(#\w+)` \| `(#\w+)` \|/gm)
  const inGuide = [...rows].map(([, name, light, dark]) => [name!, light, dark])

  expect(inGuide.length).toBeGreaterThan(5)
  expect(inGuide).toEqual(
    inGuide.map(([name]) => {
      const { light, dark } = colour(name!)
      return [name, light, dark]
    }),
  )
})

/** How many pixels clearly differ. Another version of the browser may round an edge differently. */
const differentPixels = (page: Page, one: Buffer, other: Buffer) =>
  page.evaluate(
    async (pictures) => {
      const [a, b] = await Promise.all(
        pictures.map(async (picture) => {
          const image = new Image()
          image.src = `data:image/png;base64,${picture}`
          await image.decode()
          const { width, height } = image
          const canvas = new OffscreenCanvas(width, height).getContext("2d")!
          canvas.drawImage(image, 0, 0)
          return [...canvas.getImageData(0, 0, width, height).data]
        }),
      )
      if (a!.length !== b!.length) return Infinity
      return a!.filter((value, index) => Math.abs(value - b![index]!) > 32)
        .length
    },
    [one.toString("base64"), other.toString("base64")],
  )
