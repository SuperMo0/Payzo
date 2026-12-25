import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { type ReactNode, useRef } from "react"

/** When this goes away while it has the keyboard focus, the screen's content gets it. */
export function FocusMovesOn({ children }: { children: ReactNode }) {
  const place = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(place)
  return (
    <div ref={place} className="grid gap-2">
      {children}
    </div>
  )
}
