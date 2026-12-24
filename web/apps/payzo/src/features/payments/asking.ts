import { useQueryClient } from "@tanstack/react-query"
import type { PaymentResponse } from "@/shared/api/generated/model"
import {
  getGetPaymentQueryKey,
  useGetPayment,
} from "@/shared/api/generated/payments"

type Asked = {
  state: {
    data?: Pick<PaymentResponse, "state">
    dataUpdateCount: number
    errorUpdateCount: number
  }
}

/**
 * How often to ask how a payment stands: every second while everybody waits for it, and less and less often after that. An error
 * counts like an answer. Otherwise every phone would go on asking each second while our server is down.
 */
const paceOf = ({
  state: { data, dataUpdateCount, errorUpdateCount },
}: Asked) => {
  if (data && !["sending", "checking", "settled"].includes(data.state))
    return false // it has ended
  const asked = dataUpdateCount + errorUpdateCount
  return asked < 20 ? 1_000 : asked < 60 ? 5_000 : 30_000
}

/** A payment as it stands now. Asks again until it has an ending. Without an id, there is none yet. */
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
