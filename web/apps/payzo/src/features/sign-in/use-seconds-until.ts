import { useSyncExternalStore } from "react"

/** How many seconds are left until a moment (in milliseconds since 1970), and 0 from then on. */
export const useSecondsUntil = (moment: number) =>
  useSyncExternalStore(onTick, () =>
    Math.max(0, Math.ceil((moment - Date.now()) / 1000)),
  )

/** Often enough to show every second. The component is drawn again only when the second changes. */
function onTick(tick: () => void) {
  const timer = setInterval(tick, 250)
  return () => {
    clearInterval(timer)
  }
}
