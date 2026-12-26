import { useGetBalance } from "@/shared/api/generated/linked-accounts"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import { useLastError } from "@/shared/api/use-last-error"
import { useOffline } from "@/shared/connection/connection"

/** The one that others send money to. If there is none, the oldest. Home shows what is in it in large digits. */
export const mainAccount = (accounts: LinkedAccountResponse[]) =>
  accounts.find(({ receives }) => receives) ?? accounts[0]

/** After this, a number is from before: the person may have bought something since. */
const COUNTS_FOR = 60_000

/** What is in an account. Asks the bank each time somebody looks, and remembers nothing afterwards. */
export function useBalance(id: string, isWanted = true) {
  const isOffline = useOffline()
  const balance = useGetBalance(id, {
    query: {
      enabled: isWanted,
      staleTime: COUNTS_FOR,
      refetchOnWindowFocus: "always",
      gcTime: 0,
      retry: false, // the server has already asked the bank twice when there is no answer
    },
  })
  // After an error, a number from before would look like the one from now.
  const data = balance.error ? undefined : balance.data
  const error = useLastError({ error: balance.error, data })
  return {
    amount:
      data && !isOffline && !(balance.isStale && balance.isFetching)
        ? data.amount
        : undefined,
    /** It is from this minute. */
    isNow: !balance.isStale,
    problem: error || isOffline ? { error, isOffline } : undefined,
    isAsking: balance.isFetching,
    ask: () => void balance.refetch(),
  }
}
