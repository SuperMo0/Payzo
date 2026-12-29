import { useQueryClient } from "@tanstack/react-query"
import type { PaymentResponse } from "@/shared/api/generated/model"
import {
  getGetPaymentQueryKey,
  useGetPayment,
} from "@/shared/api/generated/payments"

type Asked = {
  state: {
    data?: Pick<PaymentResponse, "state" | "amount" | "amountBack">
    dataUpdateCount: number
    errorUpdateCount: number
  }
}

const SELDOM_MS = 30_000

/**
 * How often to ask how a payment stands: every second while everybody waits for it, and less and less often after that. An error
 * counts like an answer. Otherwise every phone would go on asking each second while our server is down. Money that has arrived can still go
 * back, and an open page must not go on saying that it is there.
 */
const paceOf = ({
  state: { data, dataUpdateCount, errorUpdateCount },
}: Asked) => {
  if (data?.state === "completed")
    return (data.amountBack ?? 0) < data.amount && SELDOM_MS
  if (data && !["sending", "checking", "settled"].includes(data.state))
    return false // nothing can change any more
  const asked = dataUpdateCount + errorUpdateCount
  return asked < 20 ? 1_000 : asked < 60 ? 5_000 : SELDOM_MS
}

/** A payment as it stands now. Asks again for as long as it can change. Without an id, there is none yet. */
export function usePayment(id: string | undefined) {
  const isKnown =
    useQueryClient().getQueryData(getGetPaymentQueryKey(id ?? "")) !== undefined
  return useGetPayment(id ?? "", {
    query: {
      enabled: !!id,
      refetchInterval: paceOf,
      // The next question comes anyway. Only whoever has nothing to read yet gets the second try that every other question has.
      ...(isKnown && { retry: false }),
    },
  })
}
