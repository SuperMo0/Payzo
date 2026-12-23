import { move, OUT, SOFT } from "@/shared/movement"

/* How a payment comes into a list, and how its page grows out of it. Home needs only this much of `movement.ts`. */

/** A new screen takes less than this to come. After that, something else has brought it. */
const SOON_MS = 1_000

let tapped: { from: DOMRect; at: number } | undefined

/** For a row or a card that somebody taps: the next panel grows out of it. */
export const growsFromHere = {
  onClick: ({ currentTarget }: { currentTarget: Element }) => {
    tapped = {
      from: currentTarget.getBoundingClientRect(),
      at: performance.now(),
    }
  },
}

/** The panel of the next screen begins as large as what was tapped. */
export function growPanel(panel: Element | null) {
  const before = tapped
  tapped = undefined
  if (!panel || !before || performance.now() - before.at > SOON_MS) return
  // Nothing else moves it now (`contentComes`).
  panel.closest("main > *")?.setAttribute("data-moves-itself", "")
  const { from } = before
  const to = panel.getBoundingClientRect()
  const inset = [
    from.top - to.top,
    to.right - from.right,
    to.bottom - from.bottom,
    from.left - to.left,
  ].map((side) => `${Math.max(0, side)}px`)
  move(
    panel,
    [
      { clipPath: `inset(${inset.join(" ")} round 24px)` },
      { clipPath: "inset(0px 0px 0px 0px round 28px)" },
    ],
    { duration: 420, easing: OUT },
  )
}

/** The payment has landed in a list. */
export const land = (row: Element | null) =>
  move(
    row,
    [
      { opacity: 0, transform: "translateY(-14px) scale(.96)" },
      { transform: "none" },
    ],
    { duration: 560, delay: 120, easing: SOFT },
  )
