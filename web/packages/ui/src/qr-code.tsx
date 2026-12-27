import { useMemo } from "react"
import { cn } from "./lib/cn.ts"
import { FREE, qrSquares } from "./lib/qr-squares.ts"

type QrCodeProps = {
  text: string
  /** What a screen reader says in its place. The text itself is only for cameras. */
  label: string
  className?: string
}

/**
 * A QR code, as wide as there is room. It is dark on white in both themes, also in high contrast, because many cameras can't read one the
 * other way round. And it has nothing in the middle: a logo there takes squares away that a bad picture needs.
 */
export function QrCode({ text, label, className }: QrCodeProps) {
  const { size, path } = useMemo(() => qrSquares(text), [text])
  const whole = size + 2 * FREE
  return (
    <svg
      role="img"
      aria-label={label}
      viewBox={`${-FREE} ${-FREE} ${whole} ${whole}`}
      // Otherwise faint lines show between the squares.
      shapeRendering="crispEdges"
      className={cn("block w-full rounded-field", className)}
    >
      <path fill="#fff" d={`M${-FREE} ${-FREE}h${whole}v${whole}H${-FREE}z`} />
      <path fill="#141b4d" d={path} />
    </svg>
  )
}
