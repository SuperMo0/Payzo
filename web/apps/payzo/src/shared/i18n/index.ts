import { startLook } from "@payzo/ui/lib/look"
import type linking from "@/features/banks/words.ar.json"
import ar from "./ar.json"

declare module "@payzo/ui/lib/look" {
  interface Words {
    translation: typeof ar & typeof linking
  }
}

/** English has the same words as Arabic, also those that come later with their screens. */
const en = (): Promise<{ default: typeof ar & typeof linking }> =>
  import("./en.json")

/** Gets the words ready in the language the person chose. Call it before drawing anything. */
export const startWords = () => startLook<typeof ar>({ ar, en })
