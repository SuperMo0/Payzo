import { DirectionProvider } from "@base-ui/react/direction-provider"
import type { ReactNode } from "react"
import { useLook } from "./lib/look.ts"
import { directionOf } from "./lib/preferences.ts"

/** Goes around the whole app, so that components know which way the arrow keys and swipes go. */
export function LookProvider({ children }: { children: ReactNode }) {
  const direction = useLook(({ language }) => directionOf(language))
  return <DirectionProvider direction={direction}>{children}</DirectionProvider>
}
