import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import type { Drawing } from "../../packages/ui/src/logo/drawing.ts"

const tokens = readFileSync(
  resolve(import.meta.dirname, "../../packages/ui/src/tokens.css"),
  "utf8",
)

/** What a colour in tokens.css is on a light and on a dark screen. */
export function colour(name: string): { light: string; dark: string } {
  const value = new RegExp(`^\\s*--${name}:\\s*([^;]+);`, "m").exec(tokens)?.[1]
  if (!value) throw new Error(`tokens.css has no --${name}`)
  const [light, dark = light] = value
    .replace(/^light-dark\((.*)\)$/, "$1")
    .split(/,\s*/)
    .map((it) => /^var\(--(.*)\)$/.exec(it)?.[1] ?? it)
    .map((it) => (it.startsWith("#") ? it : colour(it).light))
  return { light: light!, dark: dark! }
}

export const WHITE = "#ffffff"

/** The colour of the letters and of the dot. */
export type Colours = readonly [ink: string, dot: string]

/** A drawing. `transform` places it in a larger picture. */
export const shape = (
  { ink, dot }: Drawing,
  [inkFill, dotFill]: Colours,
  transform?: string,
) => {
  const letters = ink.map((path) => `<path d="${path}"/>`).join("")
  const point = dot ? `<path fill="${dotFill}" d="${dot}"/>` : ""
  return `<g${transform ? ` transform="${transform}"` : ""} fill="${inkFill}" fill-rule="evenodd">${letters}${point}</g>`
}

export const svg = (width: number, height: number, content: string) =>
  `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${width} ${height}">${content}</svg>\n`
