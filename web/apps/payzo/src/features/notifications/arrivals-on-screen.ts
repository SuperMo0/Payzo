import type { QueryKey } from "@tanstack/react-query"
import {
  getBalance,
  getGetBalanceQueryKey,
  getGetLinkedAccountsQueryKey,
} from "@/shared/api/generated/linked-accounts"
import type {
  LatestPaymentsResponse,
  LinkedAccountResponse,
  PaymentDetails,
} from "@/shared/api/generated/model"
import {
  getGetLatestPaymentsQueryKey,
  getGetPaymentQueryKey,
  getGetPaymentsQueryKey,
} from "@/shared/api/generated/payments"
import { queryClient } from "@/shared/api/query-client"
import { mainAccount } from "@/shared/balance"
import { fadeAway } from "@/shared/movement"
import { changeOf, type News } from "./news"

const [PAYMENTS] = getGetPaymentsQueryKey()
const LIST_ON_HOME = getGetLatestPaymentsQueryKey()

const queries = queryClient.getQueryCache()

/** By then a question that is open now has its answer, or gets none. */
const untilAnswered = (queryKey: QueryKey) =>
  queries.find({ queryKey })?.promise?.catch(() => undefined)

/** Asks again for every list and page of payments that is on the screen now. */
export const refreshPayments = () =>
  queryClient.refetchQueries({
    type: "active",
    predicate: ({ queryKey: [address] }) =>
      typeof address === "string" && address.startsWith(PAYMENTS),
  })

/** Whether the page of this payment, which is open, has heard of it. It says it then. */
export function isOnPage(news: News) {
  const payment = queryClient.getQueryData<PaymentDetails>(
    getGetPaymentQueryKey(news.payment),
  )
  return !!payment && changeOf(payment) >= changeOf(news)
}

/** Whoever has seen the page of one of these before must not read there again how it stood then, until the new answer comes. */
export function forgetPages(news: News[]) {
  for (const { payment } of news)
    queryClient.removeQueries({
      queryKey: getGetPaymentQueryKey(payment),
      type: "inactive",
    })
}

/** The five payments on Home. There are none without an account, or while the list hasn't come. */
function listOnHome() {
  const list = queries.find<LatestPaymentsResponse>({ queryKey: LIST_ON_HOME })
  return list?.isActive() ? list.state.data?.payments : undefined
}

/**
 * The row of this payment on Home lights up for a moment, like one that isn't finished yet. Says whether there is one: the list has the
 * last five by when they were made, and it can be from before this.
 */
export function lightUp(news: News) {
  const isInList = listOnHome()?.some(
    (one) => one.id === news.payment && changeOf(one) >= changeOf(news),
  )
  const row = document
    .querySelector(`main a[href="/activity/${news.payment}"]`)
    ?.closest("li")
  if (!isInList || !row) return false
  const light = document.createElement("span")
  light.ariaHidden = "true"
  light.dataset.lights = ""
  light.className = "absolute inset-0 rounded-button stands-out"
  light.style.zIndex = "-1" // behind the words
  row.append(light)
  fadeAway(light, 900, 600)
  return true
}

/** The bank counts how often it is asked in an hour. So payments that come soon after each other share one question. */
const ASK_BANK_AT_MOST_EVERY_MS = 10_000

/** Keeps the balances on Home up to date with what arrives. */
export function followBalances() {
  let isOver = false
  /** The accounts in which something has changed. */
  const changed = new Set<string>()
  let mayAskAt = 0
  let next: ReturnType<typeof setTimeout> | undefined

  const askSoon = (news: News[]) => {
    for (const id of accountsOf(news)) changed.add(id)
    if (changed.size === 0) return
    next ??= setTimeout(
      () => {
        next = undefined
        mayAskAt = Date.now() + ASK_BANK_AT_MOST_EVERY_MS * changed.size
        for (const id of changed) void askBank(id)
        changed.clear()
      },
      Math.max(0, mayAskAt - Date.now()),
    )
  }

  /**
   * Money can come after Home has asked for its list and its balance, and before the app asks what has arrived. It is no news then, but
   * neither of them has it. They do if nothing has changed later than what the list has.
   */
  const catchUp = async (news: News[]) => {
    await untilAnswered(LIST_ON_HOME)
    const list = listOnHome()
    if (isOver || !list) return
    const last = Math.max(...list.map(changeOf))
    const missing = news.filter((one) => changeOf(one) > last)
    if (missing.length === 0) return
    void refreshPayments()
    askSoon(missing)
  }

  return {
    askSoon,
    catchUp,
    stop() {
      isOver = true
      clearTimeout(next)
    },
  }
}

/**
 * In which accounts these have changed something. What comes lands in the main one. What came back is in the one that paid, and what left
 * again did so from the one that had got it: nobody says here which that was. Money that is only on its way changes nothing there, and
 * neither does money that went back before it had arrived here.
 */
function accountsOf(news: News[]) {
  const accounts =
    queryClient.getQueryData<LinkedAccountResponse[]>(
      getGetLinkedAccountsQueryKey(),
    ) ?? []
  const main = mainAccount(accounts)
  return accounts
    .filter((account) =>
      news.some(
        ({ direction, isPart, kind }) =>
          direction === "out" ||
          isPart ||
          (kind === "received" && account === main),
      ),
    )
    .map(({ id }) => id)
}

/**
 * Asks what is in this account, if somebody sees that now. Until the answer is there the old number stays, and also if none comes. But then
 * it isn't the one from now any more. What stands there is always what the bank has said: nothing is added up here.
 */
async function askBank(account: string) {
  const queryKey = getGetBalanceQueryKey(account)
  await untilAnswered(queryKey) // that one can still be from before the money came
  const balance = queries.find({ queryKey })
  if (!balance?.isActive()) return
  const answers = () =>
    balance.state.dataUpdateCount + balance.state.errorUpdateCount
  const before = answers()
  /** Nobody sees it any more, or somebody has asked again meanwhile, and that answer counts. */
  const isTooLate = () =>
    queries.find({ queryKey }) !== balance ||
    !balance.isActive() ||
    balance.state.fetchStatus !== "idle" ||
    answers() !== before
  try {
    const now = await getBalance(account)
    if (!isTooLate()) queryClient.setQueryData(queryKey, now)
  } catch {
    if (!isTooLate())
      void queryClient.invalidateQueries({ queryKey, refetchType: "none" })
  }
}
