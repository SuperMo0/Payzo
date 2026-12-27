import type { LinkProps } from "@tanstack/react-router"
import {
  createContext,
  type Dispatch,
  type SetStateAction,
  useContext,
} from "react"
import type { IntentAccount } from "@/shared/api/generated/model"

/*
 * What somebody has typed on the way to a payment. It lives in the memory of the screens around it (`PayingSteps`) and nowhere
 * else: a phone number doesn't belong into an address, and neither into what the browser keeps. When the app locks, these
 * screens go away, and all of it with them. From the moment somebody has seen what they approve, the server knows it as a
 * payment intent, and only the id of that stands in the address.
 */

/**
 * Whom to pay: a number that was looked up, a code that was scanned, or the person of an earlier payment, whom the server knows by its id.
 */
export type Person = { name: string } & (
  | { phone: string; code?: undefined; samePersonAs?: undefined }
  | { code: string; phone?: undefined; samePersonAs?: undefined }
  | { samePersonAs: string; phone?: undefined; code?: undefined }
)

/** Why somebody is back at the amount without having asked for it. */
export type BackBecause =
  | "tookTooLong"
  | "changed"
  | "paidSince"
  | "accountGone"
  | "cantReceive"
  | "bankStopped"

export type Draft = {
  person: Person
  /** The amount as it was typed, such as "1250.5". */
  typed: string
  note: string
  /** The id of the account to pay from: the one that they chose, or have seen here. */
  from?: string
  /** The account of the payment that they try again, and whether they want to pay from it once more. */
  before?: { account: IntentAccount; isWanted: boolean }
  backBecause?: BackBecause
}

/**
 * What is known about the last approval that was given here. It outlives the screen that sent it: whoever goes back while the
 * request is on its way gets another one, and that has to say the same.
 */
export type Approval = {
  /** What they approved. */
  intent: string
  /**
   * - `asking`: the request is on its way.
   * - `unanswered`: no answer came. The payment is there, or not, and only the server knows.
   * - `notArrived`: no answer came, and after that the server said that it has no payment. The approval can still come late.
   * - `refused`: the server said no, so nothing was sent.
   * - `over`: the same, and this intent can't be approved any more.
   */
  is: "asking" | "unanswered" | "notArrived" | "refused" | "over"
  /** What the page says about a refusal. */
  says?: string
}

type Paying = {
  draft: Draft | undefined
  setDraft: Dispatch<SetStateAction<Draft | undefined>>
  /** What was typed to find somebody, every digit of it (`readPhone`). */
  phone: string
  setPhone: (phone: string) => void
  approval: Approval | undefined
  setApproval: (approval: Approval | undefined) => void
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

/** As long as nobody knows what became of an approval, no step before it comes back: somebody would pay again. */
export const isUndecided = (approval: Approval | undefined) =>
  approval?.is === "asking" || approval?.is === "unanswered"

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
