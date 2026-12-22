import { useLock } from "./api/session"

/*
 * A link opens when the finger is lifted, and the phone can lock while it is still down. The lock screen
 * takes the link away, the browser has nothing left to click on, and the tap is lost. So the app goes to
 * the link's address by itself then, behind the lock screen.
 *
 * Often it is the touch itself that locks: it tells the server that somebody uses the app (`lock.ts`),
 * and the server answers "locked". Telling it only after the click isn't enough, because the answer to
 * one tap can come in the middle of the next.
 */

/** A browser needs a moment to make a click of a tap, and never longer than this. */
const CLICK_WITHIN_MS = 500

/** The finger on a link, until the browser has made a click of it. */
let touch: { href: string; liftedAt?: number } | undefined

/** Call it once, when the app starts. `open` goes to the address of a link. */
export function keepTaps(open: (href: string) => void) {
  const openIfLocked = () => {
    if (!touch?.liftedAt || !useLock.getState().locked) return
    const { href, liftedAt } = touch
    touch = undefined
    if (Date.now() - liftedAt < CLICK_WITHIN_MS) open(href)
  }

  const onDown = ({ target, button }: PointerEvent) => {
    touch = undefined
    if (button !== 0 || useLock.getState().locked) return
    const link = target instanceof Element && target.closest("a[href]")
    if (!link) return
    touch = { href: link.getAttribute("href")! }
    // Once a link has left the page, some browsers tell only the link what the finger does.
    link.addEventListener("pointerup", onLift)
    link.addEventListener("pointercancel", forget)
  }
  const onLift = () => {
    if (!touch) return
    touch.liftedAt = Date.now()
    openIfLocked()
  }
  const forget = () => {
    touch = undefined
  }

  window.addEventListener("pointerdown", onDown, { capture: true })
  window.addEventListener("pointerup", onLift, { capture: true })
  window.addEventListener("pointercancel", forget, { capture: true })
  window.addEventListener("click", forget, { capture: true })
  useLock.subscribe(openIfLocked)
}
