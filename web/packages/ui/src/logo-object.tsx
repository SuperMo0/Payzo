import { useState } from "react"
import { cn } from "./lib/cn.ts"
import { useLook } from "./lib/look.ts"
import { Flat } from "./logo.tsx"
import ballDark from "./logo/ball-dark.avif?no-inline"
import ballDarkOld from "./logo/ball-dark.webp?no-inline"
import ballLight from "./logo/ball-light.avif?no-inline"
import ballLightOld from "./logo/ball-light.webp?no-inline"
import { mark } from "./logo/drawing.ts"
import lettersDark from "./logo/letters-dark.avif?no-inline"
import lettersDarkOld from "./logo/letters-dark.webp?no-inline"
import lettersLight from "./logo/letters-light.avif?no-inline"
import lettersLightOld from "./logo/letters-light.webp?no-inline"

/** What each picture is on a light and on a dark screen. A phone that can't show AVIF gets the WebP. */
const LETTERS = {
  size: [640, 576],
  light: [lettersLight, lettersLightOld],
  dark: [lettersDark, lettersDarkOld],
} as const
/** A picture of its own, because the dot moves from one letter to the other. */
const BALL = {
  size: [170, 170],
  light: [ballLight, ballLightOld],
  dark: [ballDark, ballDarkOld],
} as const

/**
 * The logo in 3D, the only object of the look. Give it a height. It comes after everything else on the
 * screen, and until then, or if it doesn't come at all, the flat one stands in its place. It has no name for
 * a screen reader, because it always stands on a screen that says "Payzo" somewhere else.
 */
export function LogoObject({ className }: { className?: string }) {
  const [arrived, setArrived] = useState(0)
  const isHere = arrived === 2 // they come again when the theme changes
  const count = () => {
    setArrived((pictures) => pictures + 1)
  }
  return (
    <div
      dir="ltr"
      aria-hidden
      className={cn("relative mx-auto w-60", isHere && className)}
    >
      {isHere ? null : (
        <Flat
          drawing={mark}
          className="absolute start-[18.5%] top-[9.5%] h-[65.5%]"
        />
      )}
      <div className={cn("transition-opacity", !isHere && "opacity-0")}>
        <Picture of={LETTERS} onLoad={count} className="w-full" />
        <Picture
          of={BALL}
          onLoad={count}
          className="absolute start-[54.3%] top-[13.78%] w-[21.1%]"
        />
      </div>
    </div>
  )
}

function Picture({
  of: { size, light, dark },
  onLoad,
  className,
}: {
  of: typeof LETTERS | typeof BALL
  onLoad: () => void
  className: string
}) {
  const theme = useLook(({ theme }) => theme)
  const whenDark =
    theme === "system"
      ? "(prefers-color-scheme: dark)"
      : theme === "dark"
        ? "all"
        : "not all"
  return (
    <picture>
      <source media={whenDark} type="image/avif" srcSet={dark[0]} />
      <source media={whenDark} srcSet={dark[1]} />
      <source type="image/avif" srcSet={light[0]} />
      <img
        src={light[1]}
        alt=""
        width={size[0]}
        height={size[1]}
        fetchPriority="low"
        decoding="async"
        onLoad={onLoad}
        className={className}
      />
    </picture>
  )
}
