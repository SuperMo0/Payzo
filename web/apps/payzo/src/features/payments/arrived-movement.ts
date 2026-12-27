import type { ParsedLocation } from "@tanstack/react-router"
import { wantsLessMotion } from "@payzo/ui/lib/motion"
import {
  DOWN,
  FALL,
  IN_AND_OUT,
  LIVELY,
  move,
  OUT,
  SOFT,
  UP,
} from "@/shared/movement"
import { layer, middleOf, removeAfter } from "./movement"

type Middle = ReturnType<typeof middleOf>

declare module "@tanstack/react-router" {
  interface HistoryState {
    /** Somebody comes from a notification or from the small message, so they haven't seen the money come yet. */
    arrives?: boolean
  }
}

/** The openings of such a page that somebody has asked about already, by the name that the router gives them. */
const seen = new Set<string | undefined>()

/**
 * Whether somebody hears of the money with this page, and not from a list. It says so once for each opening: after a reload, or when they
 * come back, the money lies in its place. If the app had to start for the page, a notification has opened it, or a link in an email.
 */
export function takeFirstLook({ state, pathname }: ParsedLocation) {
  const { __TSR_key: opening, arrives = false } = state
  if (seen.has(opening)) return false
  const isFirst = seen.size === 0
  seen.add(opening)
  const [start] = performance.getEntriesByType(
    "navigation",
  ) as PerformanceNavigationTiming[]
  const wasStartedHere =
    isFirst && !!start && new URL(start.name).pathname === pathname
  return wasStartedHere ? start.type === "navigate" : arrives
}

/**
 * The money falls into its seat, gets its arrow, and the rest comes up. All of it is there from the start (`shared/movement.ts`). Whoever has
 * just shown their code sees it fall on that (`fallOnCode`).
 */
export function sitDown(page: Element) {
  // Nothing else moves it now (`contentComes`).
  page.setAttribute("data-moves-itself", "")
  const code = document.querySelector("[data-part=code-before]")
  if (code) {
    fallOnCode(page, code)
    return
  }
  const part = partsOf(page)
  move(
    part("ground"),
    [{ opacity: 0, transform: "translateY(24px)" }, { transform: "none" }],
    { duration: 500, easing: SOFT },
  )
  move(
    part("money"),
    [
      { transform: "translateY(-60vh)", easing: FALL },
      { transform: "scale(1.14, .84)", offset: 0.5, easing: UP },
      { transform: "translateY(-14%)", offset: 0.72, easing: DOWN },
      { transform: "none" },
    ],
    { duration: 900, delay: 120 },
  )
  move(
    part("sign"),
    [{ opacity: 0, transform: "translateY(-80%)" }, { transform: "none" }],
    { ...LIVELY, delay: 620 },
  )
  wordsCome(page, 420)
}

const partsOf = (page: Element) => (name: string) =>
  page.querySelector(`[data-part=${name}]`)

function wordsCome(page: Element, after: number) {
  const words = [
    page.querySelector("h1"),
    ...page.querySelectorAll("[data-comes]"),
  ]
  for (const [i, one] of words.entries())
    move(
      one,
      [{ opacity: 0, transform: "translateY(16px)" }, { transform: "none" }],
      { duration: 480, delay: after + i * 80, easing: OUT },
    )
}

const FALL_MS = 560
/** From there the small balls jump, when the money has nearly sat down. */
const SEATED_MS = 1_000
const JUMP_MS = 560
const APART_MS = 80

/**
 * The money falls on my code, light blue spreads from there over it, and the money goes on to its seat. Then six small balls jump out of it,
 * and each makes the amount a little larger. As in docs/brand/new-look/build-the-mix.md, section 7.
 */
function fallOnCode(page: Element, code: Element) {
  const part = partsOf(page)
  const [ground, money] = [part("ground")!, part("money")!]
  const [on, seat] = [code, money].map((one) =>
    middleOf(one.getBoundingClientRect()),
  ) as [Middle, Middle]
  page.prepend(code) // below everything, so that the ground can cover it

  const { left, top } = ground.getBoundingClientRect()
  const from = `at ${on.x - left}px ${on.y - top}px`
  move(
    ground,
    [
      { clipPath: `circle(0px ${from})` },
      { clipPath: `circle(130vh ${from})` },
    ],
    { duration: 440, delay: FALL_MS, easing: "cubic-bezier(.5, 0, .3, 1)" },
  )
  const onCode = `translate(${on.x - seat.x}px, ${on.y - seat.y}px)`
  move(
    money,
    [
      { transform: `${onCode} translateY(-90vh)`, easing: FALL },
      { transform: `${onCode} scale(1.18, .8)`, offset: 0.46, easing: UP },
      { transform: onCode, offset: 0.54, easing: IN_AND_OUT },
      { transform: "scale(1.08, .9)", offset: 0.9, easing: UP },
      { transform: "none" },
    ],
    { duration: FALL_MS / 0.46 },
  )
  move(
    part("sign"),
    [{ opacity: 0, transform: "translateY(-80%)" }, { transform: "none" }],
    { ...LIVELY, delay: SEATED_MS },
  )
  wordsCome(page, FALL_MS + 260)
  jumpOnAmount(page.querySelector("[data-slot=amount]")!, seat)
}

function jumpOnAmount(amount: Element, seat: Middle) {
  if (wantsLessMotion()) return
  const { width } = amount.getBoundingClientRect()
  const to = middleOf(amount.getBoundingClientRect())
  const size = 22
  const balls = layer(
    Array.from(
      { length: 6 },
      () => new DOMRect(seat.x - size / 2, seat.y - size / 2, size, size),
    ),
  )
  const jumps = [...balls.children].map((ball, i) => {
    const x = to.x - seat.x + ((i - 2.5) * width) / 6.5
    const y = to.y - seat.y
    return move(
      ball,
      [
        { opacity: 0, transform: "scale(.4)", easing: UP },
        { opacity: 1, offset: 0.08, easing: UP },
        {
          transform: `translate(${x * 0.7}px, ${-50 - ((i * 37) % 44)}px)`,
          offset: 0.4,
          easing: DOWN,
        },
        {
          opacity: 1,
          transform: `translate(${x}px, ${y}px) scale(.8)`,
          offset: 0.96,
        },
        { opacity: 0, transform: `translate(${x}px, ${y}px) scale(.3)` },
      ],
      {
        duration: JUMP_MS,
        delay: SEATED_MS + i * APART_MS,
        fill: "both",
      },
    )
  })
  removeAfter(balls, jumps)

  const grows = [0, 1, 2, 3, 4, 5].flatMap((i) => [
    { transform: `scale(${0.82 + i * 0.03})`, offset: i / 6 },
    { transform: `scale(${0.88 + i * 0.03})`, offset: (i + 0.5) / 6 },
  ])
  move(amount, [...grows, { transform: "none" }], {
    duration: 6 * APART_MS,
    delay: SEATED_MS + JUMP_MS,
  })
}
