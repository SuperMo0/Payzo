import { mark, wordmarks } from "../../packages/ui/src/logo/drawing.ts"
import { colour, shape, svg, WHITE } from "./drawing.ts"

/** The pictures of docs/brand/README.md: the real logo and colours, used well and badly. */

const orange = colour("brand")
const ink = colour("ink").light
const paper = colour("paper")
const line = colour("line").light
const danger = colour("danger").light
const { ar, en } = wordmarks

/** 96 by 64 units, with the content in the middle. */
const tile = (ground: string, content: string) =>
  svg(
    96,
    64,
    `<rect x=".5" y=".5" width="95" height="63" rx="8" fill="${ground}" stroke="${line}"/>${content}`,
  )

const markInTile = "translate(32 16)"

/** Both names on one ground, the way they stand in the app. */
const names = (ground: string, fill: string) =>
  svg(
    208,
    64,
    `<rect x=".5" y=".5" width="207" height="63" rx="8" fill="${ground}" stroke="${line}"/>` +
      shape(mark, fill, "translate(16 16)") +
      shape(en, fill, "translate(60 20) scale(.9)") +
      shape(ar, fill, "translate(141 20) scale(.9)"),
  )

const words = (text: string, fill: string, size = 13) =>
  `<text x="48" y="37" text-anchor="middle" font-family="sans-serif" font-size="${size}" fill="${fill}">${text}</text>`

const wrong = (ground: string, content: string) =>
  tile(
    ground,
    content +
      `<circle cx="84" cy="12" r="7" fill="${danger}"/><path d="M81 9l6 6m0-6l-6 6" stroke="${WHITE}" stroke-width="1.75" stroke-linecap="round"/>`,
  )

const right = (ground: string, content: string) =>
  tile(
    ground,
    content +
      `<circle cx="84" cy="12" r="7" fill="${colour("success").light}"/><path d="M80.5 12.25l2.5 2.5 4.5-5" fill="none" stroke="${WHITE}" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"/>`,
  )

/** The mark on its grid, and the space around it that stays empty: one stem wide. */
function grid() {
  const lines = Array.from({ length: 33 }, (_, unit) => {
    const width = unit % 4 ? 0.04 : 0.12
    return `<path d="M${unit} 0V32M0 ${unit}H32" stroke="${ink}" stroke-width="${width}" opacity=".5"/>`
  }).join("")
  return svg(
    48,
    48,
    `<rect width="48" height="48" fill="${WHITE}"/>` +
      `<rect x="4" y="1" width="40" height="46" rx="1" fill="${colour("brand-soft").light}"/>` +
      `<rect x="12" y="9" width="24" height="30" fill="${WHITE}"/>` +
      shape(mark, orange.light, "translate(8 8)") +
      `<g transform="translate(8 8)">${lines}</g>`,
  )
}

const COLOURS = [
  "brand",
  "brand-strong",
  "brand-text",
  "brand-soft",
  "ink",
  "surface",
  "paper",
]

/** Each colour on a light screen, and below it on a dark one. */
function colours() {
  const squares = COLOURS.map((name, index) => {
    const { light, dark } = colour(name)
    const x = 6 + index * 24
    const square = (y: number, fill: string, edge: string) =>
      `<rect x="${x + 0.25}" y="${y + 0.25}" width="19.5" height="19.5" rx="4" fill="${fill}" stroke="${edge}" stroke-width=".5"/>`
    return square(6, light, line) + square(38, dark, colour("line").dark)
  }).join("")
  return svg(
    176,
    64,
    `<rect width="176" height="32" fill="${paper.light}"/><rect y="32" width="176" height="32" fill="${paper.dark}"/>${squares}`,
  )
}

export const guidePictures: Record<string, string> = {
  grid: grid(),
  colours: colours(),
  "on-white": names(paper.light, orange.light),
  "on-dark": names(paper.dark, orange.dark),
  "black-on-white": names(paper.light, ink),
  "white-on-dark": names(paper.dark, WHITE),

  "right-text-on-orange": right(orange.light, words("ادفع الآن", ink)),
  "right-white-text": right(
    colour("brand-strong").light,
    words("ادفع الآن", WHITE),
  ),
  "right-orange-text": right(
    WHITE,
    words("بلا رسوم", colour("brand-text").light),
  ),
  "wrong-white-text": wrong(orange.light, words("ادفع الآن", WHITE)),
  "wrong-orange-text": wrong(WHITE, words("بلا رسوم", orange.light)),

  "wrong-stretched": wrong(
    WHITE,
    shape(mark, orange.light, "translate(20 20) scale(1.75 .75)"),
  ),
  "wrong-tilted": wrong(
    WHITE,
    shape(mark, orange.light, "rotate(-20 48 32) translate(32 16)"),
  ),
  "wrong-mirrored": wrong(
    WHITE,
    shape(mark, orange.light, "translate(64 16) scale(-1 1)"),
  ),
  "wrong-colour": wrong(WHITE, shape(mark, "#2f6fed", markInTile)),
  "wrong-effects": wrong(
    WHITE,
    `<defs><linearGradient id="g" x2="1" y2="1"><stop stop-color="#ffd166"/><stop offset="1" stop-color="#d81b60"/></linearGradient></defs>` +
      shape(mark, "#00000040", "translate(34 19)") +
      shape(mark, "url(#g)", markInTile),
  ),
  "wrong-ground": wrong("#e8590c", shape(mark, orange.light, markInTile)),
  "wrong-crowded": wrong(
    WHITE,
    shape(mark, orange.light, "translate(4 16)") +
      `<text x="33" y="36" font-family="sans-serif" font-size="15" font-weight="700" fill="${ink}">Bank</text>`,
  ),
  "wrong-typed": wrong(
    WHITE,
    `<text x="48" y="38" text-anchor="middle" font-family="serif" font-size="22" fill="${orange.light}">Payzo</text>`,
  ),
}
