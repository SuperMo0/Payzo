import type { LinkProps } from "@tanstack/react-router"
import { createContext, useContext } from "react"
import type { IntentAccount } from "@/shared/api/generated/model"

/*
 * What somebody has typed on the way to a payment. It lives in the memory of the screens around it (`PayingSteps`) and nowhere
 * else: a phone number doesn't belong into an address, and neither into what the browser keeps. When the app locks, these
 * screens go away, and all of it with them. From the moment somebody has seen what they approve, the server knows it as a
 * payment intent, and only the id of that stands in the address.
 */

/** Whom to pay: a number that was looked up, or the person of an earlier payment, whom the server knows by its id. */
export type Person = { name: string } & (
  | { phone: string; samePersonAs?: undefined }
  | { samePersonAs: string; phone?: undefined }
)

/** Why somebody is back at the amount without having asked for it. */
export type BackBecause = "tookTooLong" | "changed"

export type Draft = {
  person: Person
  /** The amount as it was typed, such as "1250.5". */
  typed: string
  note: string
  /** The id of the account that they chose to pay from. */
  from?: string
  /** The account of the payment that they try again, and whether they want to pay from it once more. */
  before?: { account: IntentAccount; isWanted: boolean }
  backBecause?: BackBecause
}

type Paying = {
  draft: Draft | undefined
  setDraft: (draft: Draft | undefined) => void
  /** The number that was typed to find somebody. */
  phone: string
  setPhone: (phone: string) => void
  /**
   * The intent that they have approved, until the server has said what became of that. As long as nobody knows, no step before it
   * comes back: somebody would pay again.
   */
  approving: string | undefined
  setApproving: (intent: string | undefined) => void
  /** The intent of which they said that they want to pay the same again. */
  again: string | undefined
  setAgain: (intent: string) => void
}

export const PayingContext = createContext<Paying | undefined>(undefined)

export function usePaying() {
  const paying = useContext(PayingContext)
  if (!paying) throw new Error("Only for screens inside of PayingSteps")
  return paying
}

/** Where the amount for this person is typed. */
export const amountOf = ({
  person,
}: Draft): Pick<LinkProps, "to" | "params"> =>
  person.samePersonAs === undefined
    ? { to: "/pay/amount" }
    : { to: "/pay/again/$payment", params: { payment: person.samePersonAs } }

/** Every request that makes something has a key of its own, and the same one when it is sent again (docs/agents/money.md). */
export const withKey = (key: string) => ({
  headers: { "Idempotency-Key": `"${key}"` },
})
