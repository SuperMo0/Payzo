import { cn } from "cn"
import { useLook } from "./lib/look.ts"
import { type Drawing, mark, wordmarks } from "./logo/drawing.ts"

type LogoProps = { className?: string }

/**
 * The name, drawn, in the language of the app. Give it a height and one of the logo's colours:
 * `text-brand` or `text-ink`. docs/brand shows what else is allowed.
 */
export function Wordmark({ className }: LogoProps) {
  const drawing = wordmarks[useLook(({ language }) => language)]
  return (
    <Shape
      role="img"
      aria-label={drawing.name}
      drawing={drawing}
      className={className}
    />
  )
}

/** The p with two arcs, for a small or square place. The name must be written beside it. */
export const Mark = ({ className }: LogoProps) => (
  <Shape aria-hidden drawing={mark} className={className} />
)

const Shape = ({
  drawing: { width, height, path },
  className,
  ...props
}: LogoProps & {
  drawing: Drawing
  role?: "img"
  "aria-label"?: string
  "aria-hidden"?: true
}) => (
  <svg
    {...props}
    viewBox={`0 0 ${width} ${height}`}
    className={cn("w-auto fill-current", className)}
  >
    <path fillRule="evenodd" d={path} />
  </svg>
)
