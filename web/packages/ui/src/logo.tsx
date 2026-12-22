import { cn } from "./lib/cn.ts"
import { useLook } from "./lib/look.ts"
import { type Drawing, wordmarks } from "./logo/drawing.ts"

/** The name, drawn, in the language of the app. Give it a height. */
export function Wordmark({ className }: { className?: string }) {
  const { name, ...drawing } = wordmarks[useLook(({ language }) => language)]
  return <Flat drawing={drawing} name={name} className={className} />
}

/** The letters have the colour of the words around them, and the dot is orange. */
export const Flat = ({
  drawing: { width, height, ink, dot },
  name,
  className,
}: {
  drawing: Drawing
  name?: string
  className?: string
}) => (
  <svg
    role={name ? "img" : undefined}
    aria-label={name}
    aria-hidden={name ? undefined : true}
    viewBox={`0 0 ${width} ${height}`}
    fillRule="evenodd"
    className={cn("w-auto fill-current", className)}
  >
    {ink.map((path) => (
      <path key={path} d={path} />
    ))}
    {dot ? <path d={dot} className="fill-brand" /> : null}
  </svg>
)
