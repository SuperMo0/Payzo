import type { ReactNode } from "react"
import { create } from "zustand"

/**
 * What Home offers besides adding the app. Its file comes after the first screen, and only for whoever can use it. It gets the way to
 * add the app to the home screen, for whoever needs that first.
 */
export const useLateOffer = create<{
  show?: (howToAdd: ReactNode) => ReactNode
}>()(() => ({}))
