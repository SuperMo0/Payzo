import type { LucideIcon } from "lucide-react"
import { type ReactNode, useEffectEvent, useLayoutEffect, useRef } from "react"
import "./seated.css"

/** What each of the two pages is made of: the ground of the panel, the ball in its edge, and the field with the details. */
const TONES = {
  sent: {
    panel: "text-on-brand",
    ground: "bg-brand",
    ball: "ball-night",
    details: "bg-receipt",
  },
  got: {
    panel: "panel",
    ground: "bg-surface",
    ball: "ball text-on-brand",
    details: "stands-out",
  },
}

type SeatedPageProps = {
  /** Orange for money that somebody has sent, light blue for money that they got. */
  of: keyof typeof TONES
  /** The first row of the screen. The ball reaches into the middle of it. */
  top: ReactNode
  /** On the ball. */
  sign: LucideIcon
  /** With the only `h1`. */
  title: ReactNode
  amount: ReactNode
  /** `Facts` about it. */
  details: ReactNode
  /** Below the panel. */
  buttons?: ReactNode
  /** Everything is in its place. Now it can show how it came there. */
  onCome: (page: HTMLElement) => void
}

/**
 * Only money that has arrived sits in a seat: the server says `completed`. Every other way in which a payment can stand has
 * `OutcomePage`.
 */
export function SeatedPage({
  of,
  top,
  sign: Sign,
  title,
  amount,
  details,
  buttons,
  onCome,
}: SeatedPageProps) {
  const page = useRef<HTMLDivElement>(null)
  const come = useEffectEvent(onCome)
  useLayoutEffect(() => {
    come(page.current!)
  }, [])
  const tones = TONES[of]
  return (
    <div ref={page} data-seated={of} className="flex grow flex-col">
      {top}
      <div
        data-moves-itself
        data-part="panel"
        className={`@container relative flex grow flex-col items-center px-2 pb-2 text-center ${tones.panel}`}
      >
        <span
          data-part="ground"
          aria-hidden
          className={`absolute inset-0 rounded-panel border border-transparent seat ${tones.ground}`}
        />
        <span
          data-part="money"
          aria-hidden
          className={`seated flex items-center justify-center ${tones.ball}`}
        >
          <Sign data-part="sign" className="size-1/2" strokeWidth={3} />
        </span>
        {title}
        <p data-comes className="relative my-auto w-full py-2">
          {amount}
        </p>
        <div
          data-comes
          className={`relative w-full rounded-field px-4 py-1 ${tones.details}`}
        >
          {details}
        </div>
      </div>
      {buttons ? (
        <div
          data-comes
          className="mt-2 flex flex-wrap gap-2 *:not-[p]:min-w-fit *:not-[p]:flex-1"
        >
          {buttons}
        </div>
      ) : null}
    </div>
  )
}
