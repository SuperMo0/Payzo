import { wantsLessMotion } from "@payzo/ui/lib/motion"
import {
  DOWN,
  fadeAway,
  FALL,
  IN_AND_OUT,
  LIVELY,
  move,
  OUT,
  passOn,
  SOFT,
  UP,
} from "@/shared/movement"

/*
 * How the money moves on the way to somebody, as chosen in docs/brand/new-look/build-the-mix.md, sections 7 and 12.10. It never
 * decides anything: the page that says what became of a payment is there as soon as the server has said it, with every word and
 * button in its place. These movements only show how it came there. A tap or a key ends them (`shared/movement.ts`).
 */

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

/** The full name comes up as soon as it is known. */
export const nameComes = (name: Element | null) =>
  move(name, [{ opacity: 0, transform: "scale(.86)" }, { transform: "none" }], {
    duration: 500,
    easing: SOFT,
  })

const middleOf = ({ x, y, width, height }: DOMRect) => ({
  x: x + width / 2,
  y: y + height / 2,
})

/** Lies over the whole screen while something flies across it, and is gone when that has ended. */
function layer(balls: DOMRect[]) {
  const all = document.createElement("div")
  all.ariaHidden = "true"
  all.dataset.flying = ""
  all.style.cssText =
    "position: fixed; inset: 0; z-index: 30; pointer-events: none"
  for (const { x, y, width } of balls) {
    const ball = document.createElement("span")
    ball.className = "ball"
    ball.style.cssText = `position: absolute; top: ${y}px; left: ${x}px; width: ${width}px; height: ${width}px`
    all.append(ball)
  }
  document.body.append(all)
  return all
}

function removeAfter(all: Element, movements: (Animation | undefined)[]) {
  const remove = () => {
    all.remove()
  }
  Promise.all(movements.flatMap((one) => one?.finished ?? [])).then(
    remove,
    remove,
  )
}

const placesOf = (pin: Element | null) =>
  [...(pin?.children ?? [])].map((place) => place.getBoundingClientRect())

const pinOnScreen = () => document.querySelector("[data-part=pin]")

/** The PIN was wrong: its six balls jump out and fall. */
export function fallOut() {
  if (wantsLessMotion()) return
  const balls = layer(placesOf(pinOnScreen()))
  const falls = [...balls.children].map((ball, i) => {
    const aside = i - 2.5
    return move(
      ball,
      [
        { transform: "none", easing: UP },
        {
          transform: `translate(${aside * 7}px, ${-20 - ((i * 17) % 22)}px)`,
          opacity: 1,
          offset: 0.3,
          easing: "cubic-bezier(.5, 0, .9, .5)",
        },
        {
          transform: `translate(${aside * 22}px, 30vh) rotate(120deg)`,
          opacity: 0,
        },
      ],
      { duration: 700, delay: i * 12, fill: "both" },
    )
  })
  removeAfter(balls, falls)
}

let typed: { balls: DOMRect[]; at: number } | undefined

/** Call it right before the six places of the PIN go away: from here the money goes on. */
export function rememberPin() {
  typed = { balls: placesOf(pinOnScreen()), at: performance.now() }
}

const JUMP_MS = 400
const APART_MS = 36
/** When the last of the six has arrived, or nearly. */
const GATHERED_MS = 480

/** The six balls jump up and become one: the money. Says when that is there. */
function gather(to: { x: number; y: number }) {
  const before = typed
  typed = undefined
  if (
    !before?.balls.length ||
    performance.now() - before.at > SOON_MS ||
    wantsLessMotion()
  )
    return 0
  const balls = layer(before.balls)
  const jumps = [...balls.children].map((ball, i) => {
    const from = middleOf(before.balls[i]!)
    const [x, y] = [to.x - from.x, to.y - from.y]
    return move(
      ball,
      [
        { transform: "none", easing: "cubic-bezier(.2, .6, .5, 1)" },
        {
          transform: `translate(${x * 0.55}px, ${y - 36}px) scale(.95)`,
          opacity: 1,
          offset: 0.66,
          easing: FALL,
        },
        { transform: `translate(${x}px, ${y}px) scale(.6)`, opacity: 0 },
      ],
      { duration: JUMP_MS, delay: i * APART_MS, fill: "both" },
    )
  })
  removeAfter(balls, jumps)
  return GATHERED_MS
}

/** Words and buttons come up one after the other. */
function come(parts: Iterable<Element>, after: number, apart = 50) {
  for (const [i, part] of [...parts].entries())
    move(
      part,
      [{ opacity: 0, transform: "translateY(16px)" }, { transform: "none" }],
      { duration: 480, delay: after + i * apart, easing: OUT },
    )
}

/** The money has arrived: it sits down in its seat, orange spreads from there, and the check draws itself. */
export function arrive(page: Element) {
  const part = (name: string) => page.querySelector(`[data-part=${name}]`)
  const [panel, ground, money] = [
    part("panel")!,
    part("ground")!,
    part("money")!,
  ]
  const seat = middleOf(money.getBoundingClientRect())
  const after = gather(seat)
  if (!after) return

  // Until the orange is there, the panel looks as it did before.
  const before = ground.cloneNode() as Element
  before.classList.replace("bg-brand", "bg-surface")
  ground.before(before)
  fadeAway(before, 1, after + 560)
  const { top } = panel.getBoundingClientRect()
  const from = `at 50% ${seat.y - top}px`
  move(
    ground,
    [
      { clipPath: `circle(0px ${from})` },
      { clipPath: `circle(130vh ${from})` },
    ],
    { duration: 580, delay: after, easing: "cubic-bezier(.5, 0, .3, 1)" },
  )
  move(
    money,
    [
      { opacity: 0, transform: "translateY(-30%) scale(.4)" },
      { opacity: 1, offset: 0.12 },
      { transform: "none" },
    ],
    { ...LIVELY, delay: after - 80 },
  )
  const orange = document.createElement("span")
  orange.className = "ball"
  orange.style.cssText = "position: absolute; inset: 0"
  money.append(orange)
  fadeAway(orange, 300, after + 160)
  move(
    part("check"),
    [{ clipPath: "inset(0 100% 0 0)" }, { clipPath: "inset(0)" }],
    { duration: 320, delay: after + 360, easing: "cubic-bezier(.6, 0, .2, 1)" },
  )
  move(
    page.querySelector("h1"),
    [
      { opacity: 0, transform: "translateY(-40px) scale(.5)" },
      { opacity: 1, offset: 0.2 },
      { transform: "scale(1.06, 1.1)", offset: 0.45 },
      { transform: "scale(.98, .96)", offset: 0.72 },
      { transform: "none" },
    ],
    { duration: 600, delay: after + 160 },
  )
  come(page.querySelectorAll("[data-comes]"), after + 300)
}

/* Where the ball can be on the picture, in hundredths of its width from my side, and how many of its sizes above a hollow. */
const PLACES = {
  mine: { at: 17, up: 0 },
  coming: { at: 38, up: 0.56 },
  going: { at: 62, up: 0.56 },
  theirs: { at: 83, up: 0 },
}
export type Place = keyof typeof PLACES | "nowhere"

/** Seen from where the styles have put the ball, how it gets to another place. */
function seenFrom(rail: Element, end: keyof typeof PLACES) {
  const width = rail.clientWidth / 100
  const size = rail.querySelector("[data-ball]")?.clientWidth ?? 0
  const forward = document.dir === "rtl" ? -1 : 1
  return (at: number, up: number) =>
    `translate(${(at - PLACES[end].at) * width * forward}px, ${(PLACES[end].up - up) * size}px)`
}

/**
 * Right after sending, the money didn't get there at once. It falls into my hollow, where it always begins, and rolls to where
 * it is now. If nobody knows, it fades, and both hollows get their ring.
 */
export function roll(panel: Element, place: Place, wentOver: boolean) {
  const rail = panel.querySelector("[data-rail]")
  if (!rail) return
  const { left, width, bottom } = rail.getBoundingClientRect()
  const mine = document.dir === "rtl" ? 0.83 : 0.17
  const edge = panel.getBoundingClientRect().top
  const after = gather({ x: left + width * mine, y: edge })
  if (!after) return
  // A ball in a hollow has its middle there.
  const above = bottom - rail.clientHeight * 0.35 - edge

  const words = panel.querySelectorAll("[data-comes]")
  come([...words, panel.nextElementSibling!], 180)
  const parts = rail.querySelectorAll(
    "[data-amount], [data-ring-at], [data-behind], [data-back]",
  )
  const partsCome = (after: number) => {
    for (const part of parts)
      move(part, [{ opacity: 0 }, { opacity: 1 }], {
        duration: 260,
        delay: after,
      })
  }
  const falls = 400
  if (place === "nowhere") {
    const ball = document.createElement("span")
    ball.dataset.ball = "mine"
    ball.className = "ball"
    rail.append(ball)
    move(
      ball,
      [
        { opacity: 0, transform: `translateY(${-above}px) scale(.6)` },
        { opacity: 1, offset: 0.1, easing: FALL },
        { transform: "none" },
      ],
      { duration: falls, delay: after - 60 },
    )
    fadeAway(ball, 420, after + falls)
    partsCome(after + falls + 200)
    return
  }

  const ball = rail.querySelector("[data-ball]")
  const to = seenFrom(rail, place)
  const start = to(17, 0)
  const rolls = wentOver ? 1500 : place === "mine" ? 860 : 1000
  move(
    ball,
    [
      {
        opacity: 0,
        transform: `${start} translateY(${-above}px) scale(.6)`,
      },
      { opacity: 1, offset: 0.1, easing: FALL },
      { transform: start },
    ],
    { duration: falls, delay: after - 60 },
  )
  // The second one goes on where the first has ended. Until then, it doesn't count.
  const path = wentOver
    ? [
        { transform: to(17, 0), easing: DOWN },
        { transform: to(28, 0.56), offset: 0.16 },
        { transform: to(71, 0.56), offset: 0.46, easing: UP },
        { transform: to(74, 0.56), offset: 0.52, easing: DOWN },
        { transform: to(28, 0.56), offset: 0.84, easing: DOWN },
        { transform: to(17, 0) },
      ]
    : place === "mine"
      ? [
          { transform: to(17, 0), easing: IN_AND_OUT },
          { transform: to(27, 0.56), offset: 0.4, easing: IN_AND_OUT },
          { transform: to(17, 0), offset: 0.74, easing: UP },
          { transform: to(19, 0.06), offset: 0.86 },
          { transform: to(17, 0) },
        ]
      : [
          { transform: to(17, 0), easing: DOWN },
          {
            transform: to(28, 0.56),
            offset: 0.3,
            easing: "cubic-bezier(.2, .5, .3, 1)",
          },
          { transform: "none" },
        ]
  move(ball, path, {
    duration: rolls,
    delay: after - 60 + falls,
    fill: "none",
  })
  partsCome(after + falls + rolls - 160)
}

/** The bank has answered while somebody looks at the page: the ball goes on from where it was. */
export function rollOn(panel: Element, from: Place, to: Place) {
  const rail = panel.querySelector("[data-rail]")
  const ball = rail?.querySelector("[data-ball]")
  if (!rail || ball == null || to === "nowhere") return
  const place = PLACES[from === "nowhere" ? "mine" : from]
  move(
    ball,
    [
      {
        transform: seenFrom(rail, to)(place.at, place.up),
        opacity: from === "nowhere" ? 0 : 1,
      },
      { opacity: 1, offset: 0.2 },
      { transform: "none" },
    ],
    { duration: 1000, easing: "cubic-bezier(.4, 0, .3, 1)" },
  )
}

/** For a link from here to a screen with the bar, which comes up again there. */
export const bringsBar = {
  onClick: () => {
    passOn((bar) => {
      move(bar, [{ transform: "translateY(150%)" }, { transform: "none" }], {
        duration: 500,
        easing: OUT,
      })
    })
  },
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
