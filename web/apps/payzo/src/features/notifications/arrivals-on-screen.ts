import {
  getBalance,
  getGetBalanceQueryKey,
  getGetLinkedAccountsQueryKey,
} from "@/shared/api/generated/linked-accounts"
import type {
  ArrivalResponse,
  LinkedAccountResponse,
} from "@/shared/api/generated/model"
import { getGetPaymentsQueryKey } from "@/shared/api/generated/payments"
import { queryClient } from "@/shared/api/query-client"
import { mainAccount } from "@/shared/balance"
import { fadeAway } from "@/shared/movement"
import { sentenceAbout } from "./arrival-words"

const [PAYMENTS] = getGetPaymentsQueryKey()

/** Asks again for every list and page of payments that is on the screen now. */
export const refreshPayments = () =>
  queryClient.refetchQueries({
    type: "active",
    predicate: ({ queryKey: [address] }) =>
      typeof address === "string" && address.startsWith(PAYMENTS),
  })

/** The bank counts how often it is asked in an hour. So payments that come soon after each other share one question. */
const ASK_BANK_AT_MOST_EVERY_MS = 10_000

/**
 * On Home there is no message: the payment lands in the list, its row lights up once, and the bank is asked for the balance. Whoever
 * listens hears it.
 */
export function landOnHome() {
  // Always in the page, because screen readers only say what appears inside of such a place.
  const heard = document.createElement("p")
  heard.setAttribute("role", "status")
  heard.className = "sr-only"
  document.body.append(heard)

  let isOver = false
  let mayAskAt = 0
  let bank: ReturnType<typeof setTimeout> | undefined
  const askBankSoon = () => {
    bank ??= setTimeout(
      () => {
        bank = undefined
        mayAskAt = Date.now() + ASK_BANK_AT_MOST_EVERY_MS
        void askBank()
      },
      Math.max(0, mayAskAt - Date.now()),
    )
  }

  const land = async (news: ArrivalResponse[]) => {
    await refreshPayments()
    await new Promise((drawn) => setTimeout(drawn)) // TanStack Query tells the screen in the same way, just before
    // It can have locked meanwhile.
    if (isOver) return
    heard.textContent = news.map(sentenceAbout).join(" ")
    for (const { id } of news) lightUp(id)
  }

  return {
    land(news: ArrivalResponse[]) {
      void land(news)
      // Money that is only on its way changes nothing there, and neither does money that went back to somebody else.
      const isInAccount = ({ state, direction }: ArrivalResponse) =>
        state === "completed" || direction === "out"
      if (news.some(isInAccount)) askBankSoon()
    },
    stop() {
      isOver = true
      clearTimeout(bank)
      heard.remove()
    },
  }
}

/** The row stands out for a moment, like one that isn't finished yet. */
function lightUp(payment: string) {
  const row = document.querySelector(
    `main li:has(> a[href="/activity/${payment}"])`,
  )
  if (!(row instanceof HTMLElement)) return
  const light = document.createElement("span")
  light.ariaHidden = "true"
  light.dataset.lights = ""
  light.className = "absolute inset-0 rounded-button stands-out"
  light.style.zIndex = "-1" // behind the words
  row.style.cssText = "position: relative; isolation: isolate"
  row.append(light)
  fadeAway(light, 900, 600)
}

/**
 * Asks for the balance that Home shows, and for no other. Until the answer is there the old number stays, and also if none comes. But
 * then it isn't the one from now any more. What stands there is always what the bank has said: nothing is added up here.
 */
async function askBank() {
  const accounts = queryClient.getQueryData<LinkedAccountResponse[]>(
    getGetLinkedAccountsQueryKey(),
  )
  const account = mainAccount(accounts ?? [])
  if (!account) return
  const queryKey = getGetBalanceQueryKey(account.id)
  // Nobody sees it on another screen, or while it is hidden. After a lock it is gone.
  const isShown = () =>
    queryClient.getQueryCache().find({ queryKey })?.isActive() ?? false
  if (!isShown()) return
  try {
    const balance = await getBalance(account.id)
    if (isShown()) queryClient.setQueryData(queryKey, balance)
  } catch {
    void queryClient.invalidateQueries({ queryKey, refetchType: "none" })
  }
}
