import type { PaymentResponse } from "@/shared/api/generated/model"

/**
 * How a payment stands, seen by the person who looks: what the server says (`state`, ADR 0005), and for whom. Each has its own
 * words, sign and picture. Nothing is worked out here that the server hasn't said.
 */
export type Kind = ReturnType<typeof kindOf>

type Stands = Pick<
  PaymentResponse,
  "state" | "isOverdue" | "amount" | "amountBack"
>

export function kindOf(
  payment: Pick<PaymentResponse, "direction" | keyof Stands>,
) {
  const { direction, state, amount, amountBack } = payment
  if (direction === "out") return kindOfMine(payment)
  switch (state) {
    case "completed":
      return !amountBack
        ? "received"
        : amountBack <= amount
          ? "partLeft"
          : "allLeft"
    case "settled":
      return "coming"
    case "returned":
      return "lost"
    case "stopped":
      return state
    default:
      return "asking" // it was on its way already, and nobody knows any more whether it comes
  }
}

/**
 * The same for a payment that is surely one of my own, such as the one that I have just approved. If all of it came back after it had
 * arrived, it stands like one that came back before: the server calls the first completed, and to me it is the same.
 */
export function kindOfMine({ state, isOverdue, amount, amountBack }: Stands) {
  if (state === "completed" && amountBack)
    return amountBack < amount ? "partBack" : "returned"
  return state === "settled" && isOverdue ? "late" : state
}

/** Nobody knows yet how it ends. */
export const isOpen = ({ state }: Pick<PaymentResponse, "state">) =>
  state === "sending" || state === "checking"

/** The money has surely left one account, or reached the other. Only then an amount has a sign in front of it. */
export const hasMoved = (kind: Kind) =>
  [
    ...["settled", "late", "coming", "completed", "received"],
    ...["partBack", "partLeft"],
  ].includes(kind)
