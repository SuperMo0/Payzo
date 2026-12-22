import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import { describe, expect, test } from "vitest"

/*
 * Reads the colours from tokens.css and works out, with the formula of WCAG 2.2, whether people can
 * read them on top of each other. Level AA asks for 4.5 to 1 for text, and 3 to 1 for icons and the
 * edges of things people tap.
 */
const TEXT = 4.5
const SHAPE = 3

/** Every pair of colours the components use: what is on top, what is behind, and how much it needs. */
const PAIRS: [on: string, behind: string[], atLeast: number][] = [
  ["ink", ["paper", "surface", "surface-strong", "raised", "brand-soft"], TEXT],
  ["muted", ["paper", "surface", "surface-strong", "raised"], TEXT],
  ["paper", ["ink"], TEXT],
  ["on-brand", ["brand"], TEXT],
  ["on-brand-strong", ["brand-strong"], TEXT],
  ["brand-text", ["paper", "surface", "brand-soft"], TEXT],
  ["success", ["paper", "surface", "success-soft"], TEXT],
  ["warning", ["paper", "surface", "warning-soft"], TEXT],
  ["danger", ["paper", "surface", "danger-soft"], TEXT],
  ["on-danger", ["danger"], TEXT],
  ["brand", ["paper"], SHAPE],
  ["line-strong", ["paper", "surface"], SHAPE],
]

/** Colours nobody has to read: hairlines between things, shadows, and the shades behind the names. */
const NOT_READ = ["line", "scrim", "shadow", "edge"]

const css = readFileSync(
  resolve(import.meta.dirname, "../src/tokens.css"),
  "utf8",
)
const declared = new Map(
  [...css.matchAll(/^ {2}--([\w-]+): (.*(?:#|var\(--orange).*);$/gm)].map(
    ([, name, value]) => [name!, value!],
  ),
)

/** What a colour is on a light or a dark screen, such as "#f26a21". */
function colour(name: string, theme: "light" | "dark"): string {
  const value = declared.get(name)
  if (!value) throw new Error(`tokens.css has no colour named ${name}`)
  const [, light, dark] = /^light-dark\((.+), (.+)\)$/.exec(value) ?? []
  const chosen = (theme === "light" ? light : dark) ?? value
  const other = /^var\(--(.+)\)$/.exec(chosen)?.[1]
  return other ? colour(other, theme) : chosen
}

/** Relative luminance: https://www.w3.org/TR/WCAG22/#dfn-relative-luminance */
function luminance(hex: string) {
  if (!/^#[\da-f]{6}$/.test(hex)) throw new Error(`${hex} is not a full colour`)
  const [red, green, blue] = [1, 3, 5].map((start) => {
    const channel = Number.parseInt(hex.slice(start, start + 2), 16) / 255
    return channel <= 0.04045
      ? channel / 12.92
      : ((channel + 0.055) / 1.055) ** 2.4
  })
  return 0.2126 * red! + 0.7152 * green! + 0.0722 * blue!
}

function contrast(one: string, other: string) {
  const [darker, lighter] = [luminance(one), luminance(other)].sort(
    (a, b) => a - b,
  )
  return (lighter! + 0.05) / (darker! + 0.05)
}

test.each([
  ["#111111", "#f26a21", 6.17],
  ["#ffffff", "#c2510f", 4.69],
  ["#a84310", "#fff4ec", 5.58],
  ["#ff9550", "#0b0b0b", 9.06],
])("%s on %s is worked out as in issue #22: %d", (one, other, expected) => {
  expect(contrast(one, other)).toBeCloseTo(expected, 1)
})

describe.each(["light", "dark"] as const)("on a %s screen", (theme) => {
  const pairs = PAIRS.flatMap(([on, behind, atLeast]) =>
    behind.map((name) => [on, name, atLeast] as const),
  )
  test.each(pairs)("%s can be read on %s (%d to 1)", (on, behind, atLeast) => {
    expect(
      contrast(colour(on, theme), colour(behind, theme)),
    ).toBeGreaterThanOrEqual(atLeast)
  })
})

test("every colour in tokens.css is in a pair above", () => {
  const checked = new Set([
    ...PAIRS.flatMap(([on, behind]) => [on, ...behind]),
    ...NOT_READ,
  ])
  const unchecked = [...declared.keys()].filter(
    (name) => !checked.has(name) && !name.startsWith("orange-"),
  )
  expect(unchecked).toEqual([])
})
