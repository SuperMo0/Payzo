import {
  type RefObject,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
} from "react"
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

/** The pictures have been on a screen before, so the browser has them at hand. */
let areKnown = false

type LogoObjectProps = {
  className?: string
  /** Its dot goes to the other letter and back, a moment after the logo has come, and when somebody comes back. */
  hops?: boolean
  /** Its pictures are here. */
  onArrive?: () => void
}

/**
 * The logo in 3D, the only object of the look. Give it a height. It comes after everything else on the
 * screen, and until then, or if it doesn't come at all, the flat one stands in its place. It has no name for
 * a screen reader, because the page's title says "Payzo" already.
 */
export function LogoObject({
  className,
  hops = false,
  onArrive,
}: LogoObjectProps) {
  const [arrived, setArrived] = useState(() => (areKnown ? 2 : 0))
  const isHere = arrived >= 2 // they come again when the theme changes
  const ball = useRef<HTMLDivElement>(null)
  useHops(ball, hops && isHere)
  const sayArrived = useEffectEvent(() => onArrive?.())
  useEffect(() => {
    if (!isHere) return
    areKnown = true
    sayArrived()
  }, [isHere])
  const count = () => {
    setArrived((pictures) => pictures + 1)
  }
  return (
    <div
      dir="ltr"
      aria-hidden
      data-slot="logo-object"
      className={cn("relative mx-auto aspect-10/9", className)}
    >
      {isHere ? null : (
        <Flat
          drawing={mark}
          className="absolute start-[18.5%] top-[9.5%] h-[65.5%]"
        />
      )}
      <div className={cn("transition-opacity", !isHere && "opacity-0")}>
        <Picture of={LETTERS} onLoad={count} className="w-full" />
        <div
          ref={ball}
          data-part="dot"
          className="absolute start-[54.3%] top-[13.78%] w-[21.1%] origin-bottom"
        >
          <Picture of={BALL} onLoad={count} className="w-full" />
        </div>
      </div>
    </div>
  )
}

const UP = "cubic-bezier(.2, .6, .4, 1)"
const DOWN = "cubic-bezier(.6, 0, .8, .4)"
/** Where the dot sits on the other letter, in parts of its own size. */
const OTHER = "translate(-148.4%, -16%) scale(.74)"

/**
 * From one person to the other and back: what Payzo does. Not again and again, because nobody can switch it off
 * while they read what is below (WCAG 2.2.2).
 */
function useHops(ball: RefObject<HTMLElement | null>, wanted: boolean) {
  useEffect(() => {
    if (!wanted) return
    const hop = () => {
      if (
        document.hidden ||
        matchMedia("(prefers-reduced-motion: reduce)").matches
      )
        return
      ball.current?.animate(
        [
          { transform: "none", easing: UP },
          {
            transform: "translate(-74%, -92%) scale(.86)",
            offset: 0.22,
            easing: DOWN,
          },
          { transform: OTHER, offset: 0.4 },
          { transform: OTHER, offset: 0.62, easing: UP },
          {
            transform: "translate(-74%, -84%) scale(.86)",
            offset: 0.82,
            easing: DOWN,
          },
          { transform: "none" },
        ],
        1900,
      )
    }
    const soon = () => {
      clearTimeout(timer)
      timer = setTimeout(hop, 3600)
    }
    let timer: ReturnType<typeof setTimeout> | undefined
    soon()
    document.addEventListener("visibilitychange", soon)
    return () => {
      clearTimeout(timer)
      document.removeEventListener("visibilitychange", soon)
    }
  }, [ball, wanted])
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
        decoding={areKnown ? "sync" : "async"}
        // Drawn only once it is ready, so that a slow phone doesn't show the ball without it for a moment.
        onLoad={({ currentTarget }) => {
          currentTarget.decode().then(onLoad, onLoad)
        }}
        className={className}
      />
    </picture>
  )
}
