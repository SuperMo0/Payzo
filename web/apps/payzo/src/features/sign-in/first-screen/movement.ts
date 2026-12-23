import { passOn, settleAfter } from "@/shared/movement"

/*
 * How the first screen moves, as chosen in docs/brand/new-look/build-the-mix.md, section 7. The browser's own Web
 * Animations do the work, away from our code, and change only `transform` and `opacity`. Everything ends where the
 * styles have put it. So whoever wants no motion, or taps in the middle, misses nothing.
 */

const HAS_SPRINGS = CSS.supports("transition-timing-function", "linear(0, 1)")
/** Goes past its place, and comes back. */
const LIVELY = {
  duration: 800,
  easing: HAS_SPRINGS
    ? "linear(0, .123, .386, .667, .895, 1.044, 1.116, 1.13, 1.108, 1.072, 1.036, 1.009, .992, .984, .983, .987, .992, .996, .999, 1.001, 1)"
    : "cubic-bezier(.2, 1.2, .3, 1)",
}
/** The same, with less of it. */
const SOFT = HAS_SPRINGS
  ? "linear(0, .066, .215, .392, .562, .708, .823, .908, .966, 1.001, 1.021, 1.029, 1.03, 1.027, 1.022, 1.017, 1.012, 1.008, 1.004, 1.002, 1)"
  : "cubic-bezier(.2, 1.1, .3, 1)"
const OUT = "cubic-bezier(.16, 1, .3, 1)"
const UP = "cubic-bezier(.2, .6, .4, 1)"
const DOWN = "cubic-bezier(.6, 0, .8, .4)"
const FALL = "cubic-bezier(.5, 0, .9, .6)"
const IN_AND_OUT = "cubic-bezier(.65, 0, .15, 1)"

const wantsNone = () => matchMedia("(prefers-reduced-motion: reduce)").matches

/** Before it begins, a thing is where its movement starts. */
function move(
  element: Element | null | undefined,
  keyframes: Keyframe[],
  options: KeyframeAnimationOptions,
) {
  if (!element || wantsNone()) return undefined
  return element.animate(keyframes, { fill: "backwards", ...options })
}

/** Something that is only there to disappear, also when something else interrupts it. */
function fadeAway(element: Element, duration: number) {
  const fading = move(element, [{ opacity: 1 }, { opacity: 0 }], { duration })
  const remove = () => {
    element.remove()
  }
  if (fading) fading.finished.then(remove, remove)
  else remove()
}

const part = (stage: HTMLElement, name: string) =>
  stage.querySelector(`[data-part=${name}]`)

const wordsOf = (stage: HTMLElement) =>
  stage.parentElement!.querySelector("[data-first-words]")

/**
 * The words and buttons come one after the other, as soon as the ground below them is there. That comes up together
 * with the ground of the picture, from as far below.
 */
function wordsCome(
  stage: HTMLElement,
  below: number,
  ground: KeyframeAnimationOptions,
  after: number,
) {
  const words = wordsOf(stage)
  move(
    words,
    [{ transform: `translateY(${below}px)` }, { transform: "none" }],
    ground,
  )
  for (const [i, line] of [...(words?.children ?? [])].entries())
    move(
      line,
      [{ opacity: 0, transform: "translateY(18px)" }, { transform: "none" }],
      { duration: 480, delay: after + i * 60, easing: OUT },
    )
}

/** The app opens: the ball comes up into its seat, and the logo stands up on it. */
export function open(stage: HTMLElement) {
  const below = part(stage, "ball")!.getBoundingClientRect().width * 1.1
  const comesUp = { duration: 620, easing: SOFT }
  move(
    part(stage, "ground"),
    [{ transform: `translateY(${below}px)` }, { transform: "none" }],
    comesUp,
  )
  move(
    part(stage, "ball"),
    [
      { opacity: 0, transform: "translateY(46%) scale(.5)" },
      { opacity: 1, offset: 0.16 },
      { transform: "none" },
    ],
    { duration: 760, delay: 60, easing: SOFT },
  )
  move(
    part(stage, "logo"),
    [
      { opacity: 0, transform: "translateY(30%) scale(.6)" },
      { opacity: 1, offset: 0.3 }, // before the spring swings, or it would flicker
      { transform: "none" },
    ],
    { ...LIVELY, delay: 260 },
  )
  wordsCome(stage, below, comesUp, 300)
}

/** The dot of the logo drops onto its letter, as soon as its picture is here, and the letters stand. */
export function drop(stage: HTMLElement, since: number) {
  move(
    part(stage, "dot"),
    [
      { transform: "translateY(-60vh)", easing: FALL },
      { transform: "scale(1.1, .86)", offset: 0.4, easing: UP },
      { transform: "translateY(-34%)", offset: 0.62, easing: DOWN },
      { transform: "scale(1.04, .95)", offset: 0.84 },
      { transform: "none" },
    ],
    { duration: 900, delay: Math.max(0, 420 - since) },
  )
}

/** One of the things falls into its place as soon as its picture is here, and floats there for a moment. */
export function fall(thing: Element, place: number, since: number) {
  const delay = Math.max(0, 520 + place * 80 - since)
  const turn = place % 2 ? 160 : -140
  move(
    thing,
    [
      { transform: `translateY(-85vh) rotate(${turn}deg)`, easing: FALL },
      { transform: "none", offset: 0.5, easing: UP },
      {
        transform: "translateY(-16px) rotate(-5deg)",
        offset: 0.7,
        easing: DOWN,
      },
      { transform: "none" },
    ],
    { duration: 960, delay },
  )
  // It comes to rest, because nobody can switch it off while they read (WCAG 2.2.2). All of it is over in 5 seconds.
  move(
    thing.firstElementChild,
    [
      { transform: "none" },
      { transform: "translateY(-3.5%) rotate(-2.5deg)" },
      { transform: "translateY(3.5%) rotate(2.5deg)" },
      { transform: "none" },
    ],
    { duration: 3000, delay: delay + 960, easing: "ease-in-out" },
  )
}

/** Where the ball and the words are, right before the screen changes. */
export function lookAt(stage: HTMLElement) {
  const ball = part(stage, "ball")!.getBoundingClientRect()
  const words = wordsOf(stage)
  const picture = words && !wantsNone() ? wordsAsPicture(words) : undefined
  // Whatever still moves goes on from here.
  for (const animation of stage.getAnimations({ subtree: true }))
    animation.cancel()
  return { ball, words: picture }
}
type Before = ReturnType<typeof lookAt>

/** The words are gone with their screen. This is what fades away in their place. */
function wordsAsPicture(words: Element) {
  const { top, left, width } = words.getBoundingClientRect()
  const copy = words.cloneNode(true) as HTMLElement
  copy.classList.remove("bg-structure")
  copy.inert = true
  copy.dir = document.dir
  copy.style.cssText = `position: fixed; margin: 0; top: ${top}px; left: ${left}px; width: ${width}px`
  return copy
}

/** From the old size and place of the ball to the new one, with everything that hangs on it. */
function resize(stage: HTMLElement, { ball }: Before, delay = 0) {
  const now = part(stage, "ball")!.getBoundingClientRect()
  const x = ball.x + ball.width / 2 - (now.x + now.width / 2)
  const y = ball.y + ball.height / 2 - (now.y + now.height / 2)
  const options = { duration: 640, delay, easing: IN_AND_OUT }
  const transform = `translate(${x}px, ${y}px) scale(${ball.width / now.width})`
  const resizing = move(
    part(stage, "place"),
    [{ transform }, { transform: "none" }],
    options,
  )
  return { resizing, below: y, options }
}

const IN_THE_BALL =
  "translate(calc(var(--seat) * var(--across) * -1), calc(var(--seat) * var(--down) * -1)) scale(.1)"

/** Somebody starts: the things fly into the ball, and the first screen shrinks until it is the bar. */
export function shrink(stage: HTMLElement, before: Before) {
  for (const [i, thing] of stage.querySelectorAll("[data-thing]").entries())
    move(
      thing,
      [
        { visibility: "visible", transform: "none" },
        { visibility: "visible", transform: IN_THE_BALL },
      ],
      { duration: 300, delay: i * 26, easing: "cubic-bezier(.5, 0, .8, .5)" },
    )
  if (before.words) {
    stage.append(before.words)
    fadeAway(before.words, 150)
  }
  const { resizing } = resize(stage, before, 170)
  if (resizing) settleAfter(resizing)
}

/** Somebody goes back: the bar grows until it is the first screen, and the things come out of the ball. */
export function grow(stage: HTMLElement, before: Before) {
  const { below, options } = resize(stage, before)
  for (const [i, thing] of stage.querySelectorAll("[data-thing]").entries())
    move(
      thing,
      [
        { opacity: 0, transform: IN_THE_BALL },
        { opacity: 1, offset: 0.2 },
        { transform: "none" },
      ],
      { ...LIVELY, delay: 260 + i * 40 },
    )
  wordsCome(stage, below, options, 240)
}

/**
 * Somebody is signed in: the ball turns orange and is Scan now, the other places appear beside it, and the logo
 * goes from the ball to its place on Home.
 */
export function becomeBar(stage: HTMLElement) {
  const from = part(stage, "logo")!.getBoundingClientRect()
  passOn((bar) => {
    const ball = bar.querySelector("[data-ring]")
    const light = document.createElement("span")
    light.dataset.part = "light"
    ball?.prepend(light)
    fadeAway(light, 420)
    move(
      ball?.querySelector("svg"),
      [
        { opacity: 0, transform: "scale(.3)" },
        { opacity: 1, offset: 0.3 },
        { transform: "none" },
      ],
      { ...LIVELY, delay: 200 },
    )
    const signs = bar.querySelectorAll("a > :not([data-ring])")
    for (const [i, place] of signs.entries())
      move(
        place,
        [{ opacity: 0, transform: "translateY(8px)" }, { transform: "none" }],
        { duration: 360, delay: 120 + i * 14, easing: OUT },
      )
    const logo = document.querySelector("main [data-slot=logo-object]")
    if (!logo) return
    const to = logo.getBoundingClientRect()
    const x = from.x + from.width / 2 - (to.x + to.width / 2)
    const y = from.y + from.height / 2 - (to.y + to.height / 2)
    const above = { zIndex: 30 } // the bar, from which it comes
    const going = move(
      logo,
      [
        {
          ...above,
          transform: `translate(${x}px, ${y}px) scale(${from.width / to.width})`,
        },
        { ...above, transform: "none" },
      ],
      { duration: 640, easing: "cubic-bezier(.5, 0, .15, 1)" },
    )
    if (going) settleAfter(going)
  })
}
