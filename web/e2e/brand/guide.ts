import { mark, wordmarks } from "../../packages/ui/src/logo/drawing.ts"
import { type Colours, colour, shape, svg, WHITE } from "./drawing.ts"

/** The pictures of docs/brand/README.md: the real logo and colours, used well and badly. */

const orange = colour("brand").light
const ink = colour("ink")
const paper = colour("paper")
const muted = colour("muted").light
const danger = colour("danger").light
const { ar, en } = wordmarks
const onLight: Colours = [ink.light, orange]

/** 96 by 64 units, with the content in the middle. */
const tile = (ground: string, content: string) =>
  svg(
    96,
    64,
    `<rect width="96" height="64" rx="16" fill="${ground}"/>${content}`,
  )

const markInTile = "translate(32 16) scale(.32)"

/** The mark and both names on one ground. */
const names = (ground: string, colours: Colours) =>
  svg(
    208,
    64,
    `<rect width="208" height="64" rx="16" fill="${ground}"/>` +
      shape(mark, colours, "translate(16 16) scale(.32)") +
      shape(en, colours, "translate(64 21) scale(.22)") +
      shape(ar, colours, "translate(142 17) scale(.2)"),
  )

const words = (text: string, fill: string, size = 13) =>
  `<text x="48" y="37" text-anchor="middle" font-family="sans-serif" font-weight="700" font-size="${size}" fill="${fill}">${text}</text>`

const wrong = (ground: string, content: string) =>
  tile(
    ground,
    content +
      `<circle cx="82" cy="14" r="7" fill="${danger}"/><path d="M79 11l6 6m0-6l-6 6" stroke="${WHITE}" stroke-width="1.75" stroke-linecap="round"/>`,
  )

const right = (ground: string, content: string) =>
  tile(
    ground,
    content +
      `<circle cx="82" cy="14" r="7" fill="${colour("success").light}"/><path d="M78.5 14.25l2.5 2.5 4.5-5" fill="none" stroke="${WHITE}" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"/>`,
  )

/** The space around the mark that stays empty: as wide as its dot. */
function space() {
  const dot = 34
  const width = mark.width + 2 * dot
  return svg(
    width,
    width,
    `<rect width="${width}" height="${width}" rx="16" fill="${paper.light}"/>` +
      `<rect x="${dot}" y="${dot}" width="${mark.width}" height="${mark.height}" fill="none" stroke="${muted}" stroke-dasharray="3 3"/>` +
      `<circle cx="${dot + 81.5}" cy="${dot / 2}" r="17" fill="none" stroke="${muted}" stroke-dasharray="3 3"/>` +
      `<circle cx="${dot / 2}" cy="${dot + 50}" r="17" fill="none" stroke="${muted}" stroke-dasharray="3 3"/>` +
      shape(mark, onLight, `translate(${dot} ${dot})`),
  )
}

const COLOURS = [
  "paper",
  "surface",
  "raised",
  "surface-strong",
  "ink",
  "structure",
  "brand",
]

/** Each colour on a light screen, and below it on a dark one. */
function colours() {
  const squares = COLOURS.map((name, index) => {
    const { light, dark } = colour(name)
    const x = 6 + index * 24
    const square = (y: number, fill: string, edge: string) =>
      `<rect x="${x + 0.25}" y="${y + 0.25}" width="19.5" height="19.5" rx="6" fill="${fill}" stroke="${edge}" stroke-width=".5"/>`
    return (
      square(6, light, colour("line-strong").light) +
      square(38, dark, colour("line-strong").dark)
    )
  }).join("")
  return svg(
    176,
    64,
    `<rect width="176" height="32" fill="${paper.light}"/><rect y="32" width="176" height="32" fill="${paper.dark}"/>${squares}`,
  )
}

export const guidePictures: Record<string, string> = {
  space: space(),
  colours: colours(),
  "on-light": names(paper.light, onLight),
  "on-dark": names(paper.dark, [ink.dark, orange]),
  "one-colour-dark": names(orange, [ink.light, ink.light]),
  "one-colour-white": names(ink.light, [WHITE, WHITE]),

  "right-words-on-orange": right(orange, words("ادفع الآن", ink.light)),
  "wrong-white-words": wrong(orange, words("ادفع الآن", WHITE)),
  "right-orange-words": right(
    paper.light,
    words("بلا رسوم", colour("brand-text").light),
  ),
  "wrong-orange-words": wrong(paper.light, words("بلا رسوم", orange)),

  "wrong-stretched": wrong(
    paper.light,
    shape(mark, onLight, "translate(18 20) scale(.6 .24)"),
  ),
  "wrong-tilted": wrong(
    paper.light,
    shape(mark, onLight, `rotate(-20 48 32) ${markInTile}`),
  ),
  "wrong-mirrored": wrong(
    paper.light,
    shape(mark, onLight, "translate(64 16) scale(-.32 .32)"),
  ),
  "wrong-colour": wrong(
    paper.light,
    shape(mark, [orange, ink.light], markInTile),
  ),
  "wrong-ground": wrong("#f2c84b", shape(mark, onLight, markInTile)),
  "wrong-crowded": wrong(
    paper.light,
    shape(mark, onLight, "translate(6 16) scale(.32)") +
      `<text x="40" y="38" font-family="sans-serif" font-size="15" font-weight="700" fill="${ink.light}">Bank</text>`,
  ),
  "wrong-typed": wrong(
    paper.light,
    `<text x="48" y="40" text-anchor="middle" font-family="serif" font-size="26" fill="${ink.light}">زو</text>`,
  ),
}
