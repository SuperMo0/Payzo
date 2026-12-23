/*
 * What screens tell each other about a movement that goes from one to the next. The movements themselves come with
 * the screens that have them, so that nobody else downloads them.
 */

/**
 * What is on another screen comes up a little, one part after the other. It is all there from the start, and can be
 * tapped.
 */
export function contentComes(main: HTMLElement) {
  if (matchMedia("(prefers-reduced-motion: reduce)").matches) return
  const after = settled ? 240 : 0 // the screen before is still there
  /** Where the bar still has to arrive. */
  const last = settled ? 760 : after
  const parts = [...main.children].filter(
    (part) =>
      !part.matches(`[data-moves-itself]${settled ? ", header" : ""}`) &&
      part.getAnimations().length === 0,
  )
  for (const [i, part] of parts.entries())
    part.animate(
      [{ opacity: 0, transform: "translateY(14px)" }, { transform: "none" }],
      {
        duration: 480,
        delay: (part.matches("[data-comes-last]") ? last : after) + i * 40,
        easing: "cubic-bezier(.16, 1, .3, 1)",
        fill: "backwards",
      },
    )
}

let settled: Promise<unknown> | undefined

/** Large parts of the screen are moving, until this has ended. A tap ends it. */
export function settleAfter(animation: Animation) {
  const end = () => {
    animation.finish()
  }
  window.addEventListener("pointerdown", end, { capture: true, once: true })
  const over = animation.finished
    .catch(() => undefined) // something else has taken its place
    .finally(() => {
      window.removeEventListener("pointerdown", end, { capture: true })
      if (settled === over) settled = undefined
    })
  settled = over
}

/** When the screen lies still, or nothing if it does already. */
export const untilSettled = () => settled

type GoOn = (bar: HTMLElement) => void
let next: { goOn: GoOn; from: number } | undefined

/** The sign-in ends, and the bar appears in its place. What moves then is in `goOn`. */
export const passOn = (goOn: GoOn) => {
  next = { goOn, from: performance.now() }
}

/** Goes on with the movement of the screen before, unless that was a while ago. */
export function goOnFromBefore(bar: HTMLElement) {
  const before = next
  next = undefined
  if (before && performance.now() - before.from < 1000) before.goOn(bar)
}
