import type { PaymentResponse } from "@/shared/api/generated/model"

/**
 * How a payment stands, seen by the person who looks: what the server says (`state`, ADR 0005), and for whom. Each has its own
 * words, sign and picture. Nothing is worked out here that the server hasn't said.
 */
export type Kind = ReturnType<typeof kindOf>

export function kindOf({
  direction,
  state,
  isOverdue,
}: Pick<PaymentResponse, "direction" | "state" | "isOverdue">) {
  if (direction === "out")
    return state === "settled" ? "completed" : state
  switch (state) {
    case "completed":
      return "received"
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

/** Nobody knows yet how it ends. */
export const isOpen = ({ state }: Pick<PaymentResponse, "state">) =>
  state === "sending" || state === "checking"

/** The money has surely left one account, or reached the other. Only then an amount has a sign in front of it. */
export const hasMoved = (kind: Kind) =>
  ["checking", "settled", "late", "coming", "completed", "received"].includes(kind)

/** How often to ask how a payment stands: every second while everybody waits for it, and less and less often after that. */
export const paceOf = ({
  state: { data, dataUpdateCount },
}: {
  state: { data?: Pick<PaymentResponse, "state">; dataUpdateCount: number }
}) => {
  if (data && !["sending", "checking", "settled"].includes(data.state))
    return false // it has ended
  return dataUpdateCount < 20 ? 1_000 : dataUpdateCount < 60 ? 5_000 : 30_000
}
