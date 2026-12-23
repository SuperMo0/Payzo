import { wantsLessMotion } from "@payzo/ui/lib/motion"

/*
 * How things move from one screen to the next. The large movements themselves come with the screens that have them, so
 * that nobody else downloads them.
 *
 * The browser's own Web Animations do the work. Its View Transitions would be the shorter way, but while they last, they
 * lay a picture over the screen: a tap lands on that and not on the button, and older phones don't have them.
 */

const HAS_SPRINGS = CSS.supports("transition-timing-function", "linear(0, 1)")
/** Goes past its place, and comes back. */
export const LIVELY = {
  duration: 800,
  easing: HAS_SPRINGS
    ? "linear(0, .123, .386, .667, .895, 1.044, 1.116, 1.13, 1.108, 1.072, 1.036, 1.009, .992, .984, .983, .987, .992, .996, .999, 1.001, 1)"
    : "cubic-bezier(.2, 1.2, .3, 1)",
}
/** The same, with less of it. */
export const SOFT = HAS_SPRINGS
  ? "linear(0, .066, .215, .392, .562, .708, .823, .908, .966, 1.001, 1.021, 1.029, 1.03, 1.027, 1.022, 1.017, 1.012, 1.008, 1.004, 1.002, 1)"
  : "cubic-bezier(.2, 1.1, .3, 1)"
export const OUT = "cubic-bezier(.16, 1, .3, 1)"
export const UP = "cubic-bezier(.2, .6, .4, 1)"
export const DOWN = "cubic-bezier(.6, 0, .8, .4)"
export const FALL = "cubic-bezier(.5, 0, .9, .6)"
export const IN_AND_OUT = "cubic-bezier(.65, 0, .15, 1)"

/** What is on its way to its place now. */
const moving = new Set<Animation>()

/** Moves something to where the styles have put it. Before that begins, it is where the movement starts. */
export function move(
  element: Element | null | undefined,
  keyframes: Keyframe[],
  options: KeyframeAnimationOptions,
) {
  if (!element || wantsLessMotion()) return undefined
  const animation = element.animate(keyframes, {
    fill: "backwards",
    ...options,
  })
  moving.add(animation)
  const over = () => moving.delete(animation)
  animation.finished.then(over, over)
  return animation
}

/** Something that is only there to disappear, also when something else interrupts it. */
export function fadeAway(element: Element, duration: number, delay = 0) {
  const fading = move(element, [{ opacity: 1 }, { opacity: 0 }], {
    duration,
    delay,
  })
  const remove = () => {
    element.remove()
  }
  if (fading) fading.finished.then(remove, remove)
  else remove()
}

/** What the finger was on that ended the last large movement. */
let tapped: Element | undefined

/**
 * A tap or a key ends all of it. This comes before the browser looks what is under the finger, so that is already what
 * belongs there.
 */
function end({ type, target }: Event) {
  if (type === "pointerdown" && target instanceof Element) tapped = target
  for (const animation of moving) animation.finish()
}
for (const type of ["pointerdown", "keydown"])
  window.addEventListener(type, end, { capture: true })

/**
 * What is on another screen comes up a little, one part after the other. It is all there from the start, and can be
 * tapped.
 */
export function contentComes(main: HTMLElement) {
  const after = settled ? 240 : 0 // the screen before is still there
  /** Where the bar still has to arrive. */
  const last = settled ? 760 : after
  const parts = [...main.children].filter(
    (part) =>
      !part.matches(`[data-moves-itself]${settled ? ", header" : ""}`) &&
      part.getAnimations().length === 0,
  )
  for (const [i, part] of parts.entries())
    move(
      part,
      [{ opacity: 0, transform: "translateY(14px)" }, { transform: "none" }],
      {
        duration: 480,
        delay: (part.matches("[data-comes-last]") ? last : after) + i * 40,
        easing: OUT,
      },
    )
}

let settled: Promise<Element | undefined> | undefined

/** Large parts of the screen are moving, until this has ended. */
export function settleAfter(animation: Animation) {
  tapped = undefined
  const over: typeof settled = animation.finished
    .catch(() => undefined) // something else has taken its place
    .then(() => {
      if (settled === over) settled = undefined
      return tapped
    })
  settled = over
}

/** When the screen lies still, with what somebody tapped to get there sooner. Or nothing, if it lies still already. */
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

/** The bar comes back after screens that have none. */
export const barComes = (bar: HTMLElement) =>
  move(bar, [{ transform: "translateY(150%)" }, { transform: "none" }], {
    duration: 500,
    easing: OUT,
  })
