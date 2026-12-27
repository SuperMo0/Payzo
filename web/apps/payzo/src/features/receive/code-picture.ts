import { FREE, qrSquares } from "@payzo/ui/lib/qr-squares"
import { wordmarks } from "@payzo/ui/logo/drawing"
import { drawLogo, fontsFor, INK, inLines } from "@/shared/picture"

/** What goes to somebody who wants to pay me: my code, my name, and what to do with it. */
export type CodePicture = {
  language: keyof typeof wordmarks
  text: string
  name: string
  /** What whoever gets it does with it. */
  whatToDo: string
  /** Says that the money isn't real, for as long as it isn't. */
  testMoney?: string
}

/** In CSS pixels. Each is three pixels of the picture, so that it is sharp on every phone. */
const WIDTH = 360
const SCALE = 3
const EDGE = 24
const LINE = 34

const MUTED = "#3a4585"
const FIELD = "#dce5ff"

export async function drawCodePicture({
  language,
  text,
  name,
  whatToDo,
  testMoney,
}: CodePicture) {
  const font = await fontsFor(name + whatToDo + (testMoney ?? ""))
  const canvas = document.createElement("canvas")
  const context = canvas.getContext("2d")!
  const { size, path } = qrSquares(text)
  // Each square has the same whole number of pixels, so that a chat app that makes the picture smaller blurs as little as it can.
  const square = Math.floor((WIDTH * SCALE) / (size + 2 * FREE))
  const codeTop = 72 * SCALE
  const below = codeTop / SCALE + (size * square) / SCALE

  context.font = font(24, 700)
  const names = inLines(
    name,
    (some) => context.measureText(some).width <= WIDTH - 2 * EDGE,
  )
  const nameTop = below + 48
  const height = nameTop + names.length * LINE + 40

  canvas.width = WIDTH * SCALE
  canvas.height = height * SCALE
  context.fillStyle = "#fff"
  context.fillRect(0, 0, canvas.width, canvas.height)

  context.save()
  context.translate((canvas.width - size * square) / 2, codeTop)
  context.scale(square, square)
  context.fillStyle = INK
  context.fill(new Path2D(path))
  context.restore()

  context.scale(SCALE, SCALE)
  const isRtl = language === "ar"
  context.direction = isRtl ? "rtl" : "ltr"
  const write = (
    some: string,
    x: number,
    y: number,
    size: number,
    weight: 500 | 700,
    colour: string,
  ) => {
    context.font = font(size, weight)
    context.fillStyle = colour
    context.textAlign = "center"
    context.fillText(some, x, y)
  }

  const logo = wordmarks[language]
  const logoWidth = (logo.width / logo.height) * 28
  drawLogo(context, logo, isRtl ? WIDTH - EDGE - logoWidth : EDGE, 24, 28)
  if (testMoney) {
    context.font = font(12, 500)
    const width = context.measureText(testMoney).width + 24
    const from = isRtl ? EDGE : WIDTH - EDGE - width
    context.fillStyle = FIELD
    context.beginPath()
    context.roundRect(from, 24, width, 28, 14)
    context.fill()
    write(testMoney, from + width / 2, 42, 12, 500, MUTED)
  }
  for (const [i, line] of names.entries())
    write(line, WIDTH / 2, nameTop + i * LINE, 24, 700, INK)
  write(whatToDo, WIDTH / 2, nameTop + names.length * LINE + 4, 15, 500, MUTED)
  return canvas
}
