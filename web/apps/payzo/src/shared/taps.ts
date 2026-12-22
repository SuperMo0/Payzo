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

/** The click follows the finger after a moment. After this time none comes, such as after a long press. */
const CLICK_WITHIN_MS = 500

/** The finger on a link, until the browser has made a click of it. */
let touch: { href: string; area: DOMRect; liftedAt?: number } | undefined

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
    if (!(target instanceof Element)) return
    const link = target.closest<HTMLAnchorElement>("a[href]")
    if (!link) return
    touch = {
      href: link.getAttribute("href")!,
      area: link.getBoundingClientRect(),
    }
    // Once the link has left the page, the end of its touch may reach only the link (MDN, `Touch.target`).
    link.addEventListener("pointerup", onLift)
  }
  const onLift = ({ clientX: x, clientY: y }: PointerEvent) => {
    if (!touch) return
    // Browsers cancel a touch that slides away, but not a mouse that does.
    const { left, right, top, bottom } = touch.area
    if (x < left || x > right || y < top || y > bottom) return
    touch.liftedAt = Date.now()
    openIfLocked()
  }
  const onClick = () => {
    touch = undefined
  }

  window.addEventListener("pointerdown", onDown, { capture: true })
  window.addEventListener("pointerup", onLift, { capture: true })
  window.addEventListener("click", onClick, { capture: true })
  useLock.subscribe(openIfLocked)
}
