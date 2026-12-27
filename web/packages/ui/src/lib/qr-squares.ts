import { encode } from "uqr"

/** How much stays free on each side, in squares (ISO/IEC 18004). Without it, a camera doesn't find the code. */
export const FREE = 4

/**
 * The dark squares of a QR code with this text, as one path in which a square is 1 wide. So the screen, a canvas and a printed page all
 * draw the same.
 *
 * Level M can lose about a seventh of the squares, such as to glare. `uqr` writes a text that has small letters byte by byte, as
 * EMVCo wants it for payments. The package that is downloaded most, `qrcode`, would mix in shorter ways to write digits, which they forbid.
 */
export function qrSquares(text: string) {
  const { data, size } = encode(text, { ecc: "M", border: 0 })
  let path = ""
  for (const [y, row] of data.entries())
    for (let x = 0; x < size; x++) {
      if (!row[x]) continue
      const from = x
      while (row[x + 1]) x++
      path += `M${from} ${y}h${x + 1 - from}v1H${from}z`
    }
  return { size, path }
}
