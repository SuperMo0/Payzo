import { startLook } from "@payzo/ui/lib/look"
import type accounts from "@/features/banks/account-words.ar.json"
import type managing from "@/features/banks/manage-words.ar.json"
import type linking from "@/features/banks/words.ar.json"
import type guiding from "@/features/install/guide-words.ar.json"
import type installing from "@/features/install/install-words.ar.json"
import type me from "@/features/me/me-words.ar.json"
import type security from "@/features/me/words.ar.json"
import type arriving from "@/features/notifications/arrival-words.ar.json"
import type switching from "@/features/notifications/here-words.ar.json"
import type offering from "@/features/notifications/offer-words.ar.json"
import type notifying from "@/features/notifications/page-words.ar.json"
import type outcomes from "@/features/payments/outcome-words.ar.json"
import type paying from "@/features/payments/pay-words.ar.json"
import type payments from "@/features/payments/payment-words.ar.json"
import type scanning from "@/features/payments/scan/scan-words.ar.json"
import type mine from "@/features/receive/my-code-words.ar.json"
import type first from "@/features/sign-in/first-screen/first-words.ar.json"
import ar from "./ar.json"
import type codes from "./code-words.ar.json"
import type customer from "./customer-words.ar.json"
import type steps from "./step-words.ar.json"

/** All words, also those that come later with their screens. */
type AllWords = typeof ar &
  typeof customer &
  typeof steps &
  typeof accounts &
  typeof managing &
  typeof linking &
  typeof installing &
  typeof guiding &
  typeof me &
  typeof arriving &
  typeof notifying &
  typeof offering &
  typeof switching &
  typeof outcomes &
  typeof paying &
  typeof payments &
  typeof codes &
  typeof scanning &
  typeof mine &
  typeof security &
  typeof first

declare module "@payzo/ui/lib/look" {
  interface Words {
    translation: AllWords
  }
}

/** English has the same words as Arabic, in one file. */
const en = (): Promise<{ default: AllWords }> => import("./en.json")

/** Gets the words ready in the language the person chose. Call it before drawing anything. */
export const startWords = () => startLook<typeof ar>({ ar, en })
