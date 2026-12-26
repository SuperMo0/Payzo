import type { ParsedLocation } from "@tanstack/react-router"
import { DOWN, FALL, LIVELY, move, OUT, SOFT, UP } from "@/shared/movement"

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
 * The money falls into its seat, gets its arrow, and the rest comes up. All of it is there from the start (`shared/movement.ts`). The six
 * small balls of build-the-mix.md belong to the page with my code (#41), where the money falls on that.
 */
export function sitDown(page: Element) {
  const part = (name: string) => page.querySelector(`[data-part=${name}]`)
  // Nothing else moves it now (`contentComes`).
  page.setAttribute("data-moves-itself", "")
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
  const words = [
    page.querySelector("h1"),
    ...page.querySelectorAll("[data-comes]"),
  ]
  for (const [i, one] of words.entries())
    move(
      one,
      [{ opacity: 0, transform: "translateY(16px)" }, { transform: "none" }],
      { duration: 480, delay: 420 + i * 80, easing: OUT },
    )
}
