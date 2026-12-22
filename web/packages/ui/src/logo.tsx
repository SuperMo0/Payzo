import { cn } from "cn"
import { useLook } from "./lib/look.ts"
import { wordmarks } from "./logo/drawing.ts"

/**
 * The name, drawn, in the language of the app. Give it a height and one of the logo's colours:
 * `text-brand` or `text-ink`. docs/brand shows what else is allowed.
 */
export function Wordmark({ className }: { className?: string }) {
  const { name, width, height, path } =
    wordmarks[useLook(({ language }) => language)]
  return (
    <svg
      role="img"
      aria-label={name}
      viewBox={`0 0 ${width} ${height}`}
      className={cn("w-auto fill-current", className)}
    >
      <path fillRule="evenodd" d={path} />
    </svg>
  )
}
