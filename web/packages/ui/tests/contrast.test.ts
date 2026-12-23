import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import { describe, expect, test } from "vitest"
import { contrast, SHAPE, TEXT } from "./contrast.ts"

/* Reads the colours from tokens.css and works out whether people can read them on top of each other. */

/** What words stand on: the ground with its light, a card, a field on it, and a quiet button. */
const CARDS = ["paper", "glow", "surface", "raised"]
const GROUNDS = [...CARDS, "surface-strong", "control"]

/** Every pair of colours the components use: what is on top, what is behind, and how much it needs. */
const PAIRS: [on: string, behind: string[], atLeast: number][] = [
  ["ink", [...GROUNDS, "brand-soft"], TEXT],
  ["muted", GROUNDS, TEXT],
  ["on-structure", ["structure"], TEXT],
  ["on-structure-quiet", ["structure"], TEXT],
  ["on-strong", ["strong"], TEXT],
  ["on-brand", ["brand", "receipt"], TEXT],
  ["on-brand-strong", ["brand-strong"], TEXT],
  ["brand-text", [...CARDS, "brand-soft"], TEXT],
  ["success", [...CARDS, "success-soft"], TEXT],
  ["warning", [...CARDS, "warning-soft"], TEXT],
  ["danger", [...CARDS, "danger-soft"], TEXT],
  ["on-danger-strong", ["danger-strong"], TEXT],
  ["line-strong", CARDS, SHAPE],
  // The chosen part of a switch, and a message over the screen.
  ["strong", GROUNDS, SHAPE],
  // Scan in the bar.
  ["brand", ["structure"], SHAPE],
  // Two buttons that are faint against what is around them: orange on a light screen, and red on a dark
  // one. That is allowed, because their words, at 5 to 1, show where they are (WCAG 2.2, 1.4.11).
  ["brand", ["paper", "surface"], 2.2],
  ["danger-strong", ["surface"], 2.5],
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

/** The colours an orange ball goes through, from its light to its edge. */
const BALL = values.get("ball")!.match(/#[\da-f]{6}/g)!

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

test.each([
  ["#141b4d", "#f26a21", 5.3],
  ["#ffffff", "#c2470a", 5.0],
  ["#3a4585", "#bfcefc", 5.68],
  ["#ffb489", "#403e72", 5.65],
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

  test.each(BALL)("a ball can be seen, where it is %s", (orange) => {
    // Scan, in the bar.
    expect(contrast(orange, colour("structure", theme))).toBeGreaterThanOrEqual(
      SHAPE,
    )
    // A digit of a PIN is too faint in its empty place. That is allowed, because the ring of `line-strong`
    // around it, with 3 to 1 in the list above, shows where it is (WCAG 2.2, 1.4.11).
    expect(contrast(orange, colour("raised", theme))).toBeGreaterThanOrEqual(
      1.6,
    )
  })
})

test("every colour with a class is in a pair above", () => {
  const checked = PAIRS.flatMap(([on, behind]) => [on, ...behind])
  expect(names).not.toEqual([])
  expect([...new Set([...checked, ...NOT_READ])].sort()).toEqual(names.sort())
})
