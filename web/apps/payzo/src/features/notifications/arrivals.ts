import { QueryObserver } from "@tanstack/react-query"
import type { RegisteredRouter } from "@tanstack/react-router"
import {
  getArrivals,
  getGetArrivalsQueryKey,
} from "@/shared/api/generated/arrivals"
import type { ArrivalsResponse } from "@/shared/api/generated/model"
import { queryClient } from "@/shared/api/query-client"
import { ServerError, UnreachableError } from "@/shared/api/send"
import { useLock } from "@/shared/api/session"
import { changeOf, type News, newsIn } from "./news"
import { isInFront, type PushedNotification, tellIn } from "./tell-arrivals"

/*
 * How an open app hears that money has arrived or gone back. Every few seconds it asks the server for the last few payments and parts, and
 * what wasn't there before is news. ADR 0011 says why it asks. Nothing of this stays: after a lock, or when somebody else signs in, it
 * begins anew, and what is there by then is no news.
 */

const LAST_FEW = 5

/** On Home and beside my own code, people wait for it. */
const WAITING_MS = 5_000
const ELSEWHERE_MS = 15_000
/** So that not every open app goes on asking every few seconds while our server is in trouble. */
const IN_TROUBLE_MS = 60_000
/** On a slow line a question gets lost now and then. After so many in a row it is more than that. */
const LOST_ARE_TROUBLE = 3

/** It is locked or signed out, or a server of another release doesn't know the question. Asking again won't change that. */
const REFUSALS = [401, 403, 404]

let listening: ReturnType<typeof listen> | undefined

/** Begins, unless it goes on already. Call it when somebody has opened the app, signed in or unlocked it. */
export function listenForArrivals(router: RegisteredRouter) {
  listening ??= listen(router)
}

/**
 * A notification about a payment has reached the phone. Says whether the app tells the person instead: now, or once they have typed
 * their PIN. If it can't after all, it gives the notification back.
 */
export const sayInstead = async (notification: PushedNotification) =>
  (await listening?.sayInstead(notification)) ?? false

/** One payment can be news twice: when it is on its way, and when it is there. */
const nameOf = ({ tag, kind }: News) => `${tag} ${kind}`

function listen(router: RegisteredRouter) {
  const params = { limit: LAST_FEW }
  /** How many questions in a row got no answer from our server, also when only the gateway in front of it answered. */
  let lost = 0
  const ask = async ({ signal }: { signal: AbortSignal }) => {
    try {
      const answer = await getArrivals(params, { signal })
      lost = 0
      return answer
    } catch (error) {
      lost = error instanceof UnreachableError ? lost + 1 : LOST_ARE_TROUBLE
      throw error
    }
  }
  const askAgainAfter = (error: Error | null) => {
    const usual = ["/", "/receive"].includes(router.state.location.pathname)
      ? WAITING_MS
      : ELSEWHERE_MS
    if (!error || lost < LOST_ARE_TROUBLE) return usual
    const asTold = error instanceof ServerError && error.retryAfterSeconds
    return asTold ? Math.max(usual, asTold * 1000) : IN_TROUBLE_MS
  }
  const options = () => ({
    queryKey: getGetArrivalsQueryKey(params),
    queryFn: ask,
    // Without a connection it waits, and asks as soon as there is one. In the background it asks nothing either.
    networkMode: "online" as const,
    refetchOnWindowFocus: "always" as const,
    refetchInterval: ({ state }: { state: { error: Error | null } }) =>
      askAgainAfter(state.error),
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

  /** @param notified The tag of a notification that has just come. What it is about is news also if it was there before. */
  const hear = (answer: ArrivalsResponse, notified?: unknown) => {
    const all = newsIn(answer)
    if (!before) {
      before = new Set(all.map(nameOf))
      const oldest = answer.arrivals[LAST_FEW - 1]
      if (oldest) since = changeOf(oldest)
      void teller.catchUp(all)
    }
    const wasThere = (one: News) =>
      before!.has(nameOf(one)) || changeOf(one) <= since
    const news = all.filter(
      (one) =>
        !told.has(nameOf(one)) && (one.tag === notified || !wasThere(one)),
    )
    if (news.length > 0) {
      for (const one of news) told.add(nameOf(one))
      const parts = news.filter(({ isPart }) => isPart).length
      teller.tell(news, Math.max(parts, news.length - parts) === LAST_FEW)
    }
    return all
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
      if (error instanceof ServerError && REFUSALS.includes(error.status))
        stop()
      else if (data) hear(data)
    }),
    // The app forgets all answers when it locks, and when somebody signs out or in.
    queryClient.getQueryCache().subscribe(({ type, query }) => {
      if (type === "removed" && query === asking.getCurrentQuery()) stop()
    }),
    // On some screens it asks more often than on others.
    router.subscribe("onRendered", () => {
      asking.setOptions(options())
    }),
  ]

  return {
    async sayInstead(notification: PushedNotification) {
      const { data, error } = await asking.refetch()
      // It can have locked meanwhile, or somebody has left it.
      if (isOver || !isInFront() || error || !data) return false
      const { tag } = notification
      const all = hear(data, tag)
      // "You got it" can come so late that a part has gone back since. It isn't true any more, and the part is news of its own.
      if (all.some((one) => one.isPart && tag === `payment-${one.payment}`))
        return true
      if (!all.some((one) => one.tag === tag)) return false
      teller.keep(tag, notification)
      return true
    },
  }
}
