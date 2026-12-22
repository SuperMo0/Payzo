import { type RefObject, useLayoutEffect } from "react"

/**
 * For something that goes away while its own button has the keyboard focus. The focus then moves to the
 * screen's content. Otherwise people who use a keyboard or a screen reader would have to start again
 * from the top of the page.
 */
export function useFocusOnContentAfter(ref: RefObject<HTMLElement | null>) {
  useLayoutEffect(() => {
    const element = ref.current
    return () => {
      if (element?.contains(document.activeElement))
        document.querySelector("main")?.focus({ preventScroll: true })
    }
  }, [ref])
}
