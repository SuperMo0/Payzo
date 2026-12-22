/*
 * How well a colour can be told from another one, with the formula of WCAG 2.2. Level AA asks for 4.5 to 1
 * for text, and 3 to 1 for icons, the edges of things people tap, and the ring around what has the focus.
 */
export const TEXT = 4.5
export const SHAPE = 3

/** Two colours such as "#f26a21": 1 if they are the same, 21 for black on white. */
export function contrast(one: string, other: string) {
  const [darker, lighter] = [luminance(one), luminance(other)].sort(
    (a, b) => a - b,
  )
  return (lighter! + 0.05) / (darker! + 0.05)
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
