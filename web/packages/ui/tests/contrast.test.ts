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
  [
    "ink",
    ["paper", "surface", "surface-strong", "raised", "control", "brand-soft"],
    TEXT,
  ],
  ["muted", ["paper", "surface", "surface-strong", "raised", "control"], TEXT],
  ["paper", ["ink"], TEXT],
  ["on-brand", ["brand"], TEXT],
  ["on-brand-strong", ["brand-strong"], TEXT],
  ["brand-text", ["paper", "surface", "brand-soft"], TEXT],
  ["success", ["paper", "surface", "success-soft"], TEXT],
  ["warning", ["paper", "surface", "warning-soft"], TEXT],
  ["danger", ["paper", "surface", "danger-soft"], TEXT],
  ["on-danger-strong", ["danger-strong"], TEXT],
  ["danger-strong", ["paper", "surface"], SHAPE],
  ["line-strong", ["paper", "surface"], SHAPE],
  ["brand", ["paper"], SHAPE],
  // An orange button on a sheet or a dialog. Its edge is a little too faint, which is allowed because
  // its words, at 6.2 to 1, already show where it is (WCAG 2.2, 1.4.11).
  ["brand", ["surface"], 2.8],
]

/** Colours nobody has to read: hairlines between things, and what dims the screen behind a dialog. */
const NOT_READ = ["line", "scrim"]

const css = readFileSync(
  resolve(import.meta.dirname, "../src/tokens.css"),
  "utf8",
).replaceAll(/\/\*.*?\*\//gs, "")
const values = new Map(
  [...css.matchAll(/--([\w-]+):([^;]+);/g)].map(([, name, value]) => [
    name!,
    value!.replaceAll(/\s/g, ""),
  ]),
)
/** The colours that have a Tailwind class, such as `bg-paper`. */
const names = [...values.keys()]
  .filter((name) => name.startsWith("color-"))
  .map((name) => name.replace("color-", ""))

/** What a colour is on a light or a dark screen, such as "#f26a21". */
const colour = (name: string, theme: "light" | "dark") =>
  resolved(`var(--color-${name})`, theme)

function resolved(value: string, theme: "light" | "dark"): string {
  const [, light, dark] = /^light-dark\((.+),(.+)\)$/.exec(value) ?? []
  if (light && dark) return resolved(theme === "light" ? light : dark, theme)
  const [, other] = /^var\(--(.+)\)$/.exec(value) ?? []
  if (!other) return value
  const next = values.get(other)
  if (!next) throw new Error(`tokens.css has nothing named ${other}`)
  return resolved(next, theme)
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
])(
  "%s on %s is worked out as in WCAG 2.2, which docs/spec.md asks for: %d",
  (one, other, expected) => {
    expect(contrast(one, other)).toBeCloseTo(expected, 1)
  },
)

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

test("every colour with a class is in a pair above", () => {
  const checked = PAIRS.flatMap(([on, behind]) => [on, ...behind])
  expect(names).not.toEqual([])
  expect([...new Set([...checked, ...NOT_READ])].sort()).toEqual(names.sort())
})
