import { create } from "zustand"
import { persist } from "zustand/middleware"

/** Whether Home still offers something. Me always has it. Remembered on this phone under this name, and nowhere else. */
export function seenOffer(name: string) {
  const useSeen = create(
    persist<{ seen: boolean }>(() => ({ seen: false }), { name }),
  )
  /** Takes the offer away from Home for good. */
  const hide = () => {
    try {
      useSeen.setState({ seen: true })
    } catch {
      // It is hidden, but the phone has no room to remember that: it is back when the app opens again.
    }
  }
  return [useSeen, hide] as const
}
