import { type Drawing, wordmarks } from "@payzo/ui/logo/drawing"

/*
 * Draws a receipt as a picture, because that is what people send each other. It leaves the app, so its colours don't follow the
 * theme. The browser's own canvas is enough for a few lines of text. The libraries that turn a part of the page into a picture
 * weigh 10 kB (modern-screenshot 4.7) or 86 (html-to-image 2.3), against 2 for this, and pack our letters into each picture first.
 */

export type Receipt = {
  language: keyof typeof wordmarks
  /** Says that the money isn't real, for as long as it isn't. */
  testMoney?: string
  /** What happened, in the words of the app. */
  title: string
  /** What nobody knows yet. It stands right below that, as easy to read as everything else. */
  caveat?: string
  /** The check mark is only for money that has arrived. */
  hasArrived: boolean
  amount: { number: string; sign: string }
  /** A name and what it says. A value of several lines is one that must not be broken anywhere else. */
  lines: { name: string; value: string | string[]; isCode?: boolean }[]
}

type Style = {
  size?: number
  weight?: 500 | 700
  colour?: string
  align?: CanvasTextAlign
  ltr?: boolean
}

/** In CSS pixels. Each is three pixels of the picture, so that it is sharp on every phone. */
const WIDTH = 360
const SCALE = 3
const EDGE = 24
const LINE = 24

const PAPER = "#ffffff"
const INK = "#141b4d"
const MUTED = "#3a4585"
const FIELD = "#dce5ff"
const HAIRLINE = "#141b4d2e"
const ORANGE = "#f26a21"

export async function drawReceipt(canvas: HTMLCanvasElement, receipt: Receipt) {
  const { fontFamily } = getComputedStyle(document.body)
  const font = (size: number, weight: 500 | 700) =>
    `${weight} ${size}px ${fontFamily}`
  // A canvas doesn't wait for letters that the page hasn't needed yet.
  const text = JSON.stringify(receipt)
  await Promise.all(
    ([500, 700] as const).map((weight) =>
      document.fonts.load(font(16, weight), text),
    ),
  )

  const context = canvas.getContext("2d")!
  const isRtl = receipt.language === "ar"
  const [start, end] = isRtl ? [WIDTH - EDGE, EDGE] : [EDGE, WIDTH - EDGE]
  const [atStart, atEnd] = isRtl
    ? (["right", "left"] as const)
    : (["left", "right"] as const)

  const nameWidth = 110
  const rows = receipt.lines.map(({ name, value, isCode }) => {
    context.font = font(15, 700)
    const room = WIDTH - 2 * EDGE - nameWidth
    const lines = Array.isArray(value)
      ? value
      : inLines(value, (some) => context.measureText(some).width <= room)
    return { name, lines, isCode }
  })
  /** Everything below the title moves down by this. */
  const caveatHeight = receipt.caveat ? 28 : 0
  const top = 218 + caveatHeight
  const height =
    top +
    rows.reduce((sum, { lines }) => sum + lines.length * LINE + 16, 0) +
    12

  canvas.width = WIDTH * SCALE
  canvas.height = height * SCALE
  context.scale(SCALE, SCALE)
  context.fillStyle = PAPER
  context.fillRect(0, 0, WIDTH, height)

  const write = (
    some: string,
    x: number,
    y: number,
    {
      size = 15,
      weight = 500,
      colour = INK,
      align = atStart,
      ltr = !isRtl,
    }: Style = {},
  ) => {
    context.font = font(size, weight)
    context.fillStyle = colour
    context.textAlign = align
    context.direction = ltr ? "ltr" : "rtl"
    context.fillText(some, x, y)
  }

  const logo = wordmarks[receipt.language]
  const logoHeight = 28
  const logoWidth = (logo.width / logo.height) * logoHeight
  drawLogo(context, logo, isRtl ? start - logoWidth : start, 26, logoHeight)
  if (receipt.testMoney) {
    context.font = font(12, 500)
    const width = context.measureText(receipt.testMoney).width + 24
    context.fillStyle = FIELD
    context.beginPath()
    context.roundRect(isRtl ? end : end - width, 26, width, 28, 14)
    context.fill()
    write(receipt.testMoney, (isRtl ? end : end - width) + width / 2, 44, {
      size: 12,
      colour: MUTED,
      align: "center",
    })
  }

  write(
    receipt.title,
    WIDTH / 2 - (receipt.hasArrived ? (isRtl ? 14 : -14) : 0),
    116,
    {
      size: 21,
      weight: 700,
      align: "center",
    },
  )
  if (receipt.hasArrived) {
    const width = context.measureText(receipt.title).width
    const x = WIDTH / 2 + (isRtl ? width / 2 - 2 : -width / 2 - 18)
    context.strokeStyle = INK
    context.lineWidth = 3
    context.lineCap = context.lineJoin = "round"
    context.beginPath()
    context.moveTo(x, 109)
    context.lineTo(x + 6, 115)
    context.lineTo(x + 18, 102)
    context.stroke()
  }

  if (receipt.caveat) write(receipt.caveat, WIDTH / 2, 142, { align: "center" })

  const { number, sign } = receipt.amount
  const baseline = 172 + caveatHeight
  const size = number.length > 9 ? 34 : 46
  context.font = font(size, 700)
  const numberWidth = context.measureText(number).width
  context.font = font(18, 500)
  const signWidth = context.measureText(sign).width
  const whole = numberWidth + 8 + signWidth
  const from = (WIDTH - whole) / 2
  write(number, isRtl ? from + signWidth + 8 : from, baseline, {
    ...{ size, weight: 700, align: "left", ltr: true },
  })
  write(sign, isRtl ? from : from + numberWidth + 8, baseline, {
    ...{ size: 18, align: "left" },
  })

  let y = top
  for (const [i, { name, lines, isCode }] of rows.entries()) {
    if (i > 0) {
      context.fillStyle = HAIRLINE
      context.fillRect(EDGE, y - 22, WIDTH - 2 * EDGE, 1)
    }
    write(name, start, y, { colour: MUTED })
    for (const line of lines) {
      write(line, end, y, {
        ...{ weight: 700, align: atEnd, ltr: isCode ? true : !isRtl },
      })
      y += LINE
    }
    y += 16
  }
}

function drawLogo(
  context: CanvasRenderingContext2D,
  { ink, dot, height }: Drawing,
  x: number,
  y: number,
  size: number,
) {
  context.save()
  context.translate(x, y)
  context.scale(size / height, size / height)
  context.fillStyle = INK
  for (const path of ink) context.fill(new Path2D(path), "evenodd")
  context.fillStyle = ORANGE
  if (dot) context.fill(new Path2D(dot))
  context.restore()
}

/** Breaks a long name between its words, and a word that is wider than the line between its letters. */
function inLines(text: string, fits: (line: string) => boolean) {
  const lines: string[] = []
  for (const word of text.split(" ")) {
    const last = lines.at(-1)
    if (last !== undefined && fits(`${last} ${word}`))
      lines[lines.length - 1] = `${last} ${word}`
    else lines.push(...(fits(word) ? [word] : inPieces(word, fits)))
  }
  return lines
}

/** Knows what people see as one letter, such as one with its marks. */
const LETTERS = new Intl.Segmenter()

function inPieces(word: string, fits: (line: string) => boolean) {
  const pieces: string[] = []
  let piece = ""
  for (const { segment } of LETTERS.segment(word)) {
    if (piece && !fits(piece + segment)) {
      pieces.push(piece)
      piece = ""
    }
    piece += segment
  }
  return [...pieces, piece]
}
