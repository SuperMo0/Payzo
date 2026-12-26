import { QueryObserver } from "@tanstack/react-query"
import type { RegisteredRouter } from "@tanstack/react-router"
import {
  getArrivals,
  getGetArrivalsQueryKey,
} from "@/shared/api/generated/arrivals"
import type {
  ArrivalResponse,
  ArrivalsResponse,
} from "@/shared/api/generated/model"
import { queryClient } from "@/shared/api/query-client"
import { ServerError } from "@/shared/api/send"
import { noteUse, useLock } from "@/shared/api/session"
import { type Notification, tellIn } from "./tell-arrivals"

/*
 * How an open app hears that money has arrived. Every few seconds it asks the server for the last few payments that came, and what
 * wasn't there before is news. ADR 0011 says why it asks. Nothing of this stays: after a lock, or when somebody else signs in, it
 * begins anew, and what is there by then is no news.
 */

const LAST_FEW = 5

const ON_HOME_MS = 5_000
const ELSEWHERE_MS = 15_000
/** So that not every open app goes on asking every few seconds while our server is down. */
const AFTER_ERROR_MS = 60_000

let listening: ReturnType<typeof listen> | undefined

/** Begins, unless it goes on already. Call it when somebody has opened the app, signed in or unlocked it. */
export function listenForArrivals(router: RegisteredRouter) {
  listening ??= listen(router)
}

/**
 * A notification about a payment has reached the phone. Says whether the app tells the person instead: now, or once they have typed
 * their PIN. If it can't after all, it gives the notification back.
 */
export const sayInstead = async (payment: string, notification: Notification) =>
  (await listening?.sayInstead(payment, notification)) ?? false

/** One payment can be news twice: when it is on its way, and when it is there. */
const newsOf = ({ id, state }: ArrivalResponse) => `${id} ${state}`

function listen(router: RegisteredRouter) {
  const params = { limit: LAST_FEW }
  const options = () => ({
    queryKey: getGetArrivalsQueryKey(params),
    queryFn: ({ signal }: { signal: AbortSignal }) => {
      noteUse()
      return getArrivals(params, { signal })
    },
    // Without a connection it waits, and asks as soon as there is one. In the background it asks nothing either.
    networkMode: "online" as const,
    refetchOnWindowFocus: "always" as const,
    refetchInterval: ({ state }: { state: { error: Error | null } }) =>
      state.error
        ? AFTER_ERROR_MS
        : router.state.location.pathname === "/"
          ? ON_HOME_MS
          : ELSEWHERE_MS,
    retry: false,
    gcTime: 0,
  })
  const asking = new QueryObserver(queryClient, options())
  const teller = tellIn(router)

  /** What was there when this began. */
  let before: Set<string> | undefined
  /** If there was more than the app hears of, that is older than this. It comes into the answer when something else leaves it. */
  let since = -Infinity
  const told = new Set<string>()

  const hear = ({ arrivals }: ArrivalsResponse, notified?: string) => {
    if (!before) {
      before = new Set(arrivals.map(newsOf))
      const oldest = arrivals[LAST_FEW - 1]
      if (oldest) since = Date.parse(oldest.changedAt)
    }
    const wasThere = (one: ArrivalResponse) =>
      before!.has(newsOf(one)) || Date.parse(one.changedAt) <= since
    const news = arrivals.filter(
      (one) =>
        !told.has(newsOf(one)) && (one.id === notified || !wasThere(one)),
    )
    if (news.length === 0) return
    for (const one of news) told.delete(newsOf(one))
    teller.tell(news, news.length === LAST_FEW)
  }

  let isOver = false
  const stop = () => {
    isOver = true
    listening = undefined
    for (const end of ends) end()
    asking.destroy()
    teller.stop({ isLocked: useLock.getState().locked })
  }
  const ends = [
    asking.subscribe(({ data, error }) => {
      // It is locked or signed out, or a server of another release doesn't know the question. Asking again won't change that.
      if (error instanceof ServerError && error.status < 500) stop()
      else if (data) hear(data)
    }),
    // The app forgets all answers when it locks, and when somebody signs out or in.
    queryClient.getQueryCache().subscribe(({ type, query }) => {
      if (type === "removed" && query === asking.getCurrentQuery()) stop()
    }),
    // On Home it asks more often than elsewhere.
    router.subscribe("onRendered", () => {
      asking.setOptions(options())
    }),
  ]

  return {
    async sayInstead(payment: string, notification: Notification) {
      const { data, error } = await asking.refetch()
      // It can have locked meanwhile.
      if (isOver || error || !data) return false
      hear(data, payment)
      if (!data.arrivals.some(({ id }) => id === payment)) return false
      teller.keep(payment, notification)
      return true
    },
  }
}
