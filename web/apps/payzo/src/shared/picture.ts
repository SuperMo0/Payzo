import type { Drawing } from "@payzo/ui/logo/drawing"

/*
 * What the pictures that leave the app have in common: a receipt, and somebody's own code. Each is drawn on a canvas. Their colours don't
 * follow the theme.
 */

export const INK = "#141b4d"
const ORANGE = "#f26a21"

/** Our letters for a canvas. It doesn't wait for those that the page hasn't needed yet, so say with what `text` it is for. */
export async function fontsFor(text: string) {
  const { fontFamily } = getComputedStyle(document.body)
  const font = (size: number, weight: 500 | 700) =>
    `${weight} ${size}px ${fontFamily}`
  await Promise.all(
    ([500, 700] as const).map((weight) =>
      document.fonts.load(font(16, weight), text),
    ),
  )
  return font
}

export function drawLogo(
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
export function inLines(text: string, fits: (line: string) => boolean) {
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

export async function fileOf(canvas: HTMLCanvasElement, name: string) {
  const picture = await new Promise<Blob | null>((done) => {
    canvas.toBlob(done, "image/png")
  })
  if (!picture) throw new Error("The browser made no picture")
  return new File([picture], name, { type: picture.type })
}

/** Whether the phone has a menu that takes such a picture. Not every browser can say it, although the types say so. */
export function canShare() {
  const phone = navigator as Partial<Navigator>
  const some = new File([], "payzo.png", { type: "image/png" })
  return phone.canShare?.({ files: [some] }) ?? false
}

/** For a browser that has nothing to share with, such as one on a computer. */
function save(file: File) {
  const link = document.createElement("a")
  link.href = URL.createObjectURL(file)
  link.download = file.name
  link.click()
  // The browser has begun to save it by then.
  setTimeout(() => {
    URL.revokeObjectURL(link.href)
  }, 10_000)
}

/**
 * Gives a picture to the phone's own menu for sharing, or saves it where there is none. Call it right after a tap, or a browser refuses.
 * Whoever closes the menu again has only changed their mind.
 */
export async function sharePicture(file: File) {
  if (!canShare()) {
    save(file)
    return
  }
  try {
    await navigator.share({ files: [file] })
  } catch (error) {
    if (!(error instanceof DOMException && error.name === "AbortError"))
      throw error
  }
}
