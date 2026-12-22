import { startLook } from "@payzo/ui/lib/look"
import ar from "./ar.json"

declare module "@payzo/ui/lib/look" {
  interface Words {
    translation: typeof ar
  }
}

/** Gets the words ready in the language the person chose. Call it before drawing anything. */
export const startWords = () => startLook({ ar, en: () => import("./en.json") })
