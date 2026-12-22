import type { QueryClient } from "@tanstack/react-query"
import { redirect } from "@tanstack/react-router"
import { finishLink } from "@/shared/api/generated/bank-links"
import { getGetLinkedAccountsQueryKey } from "@/shared/api/generated/linked-accounts"
import { getGetMeQueryKey } from "@/shared/api/generated/me"
import { refusalOf } from "@/shared/api/problem-of"
import { useLock, whoIsSignedIn } from "@/shared/api/session"
import { keepAnswer, takeAnswer } from "./answer"
import { tellHome } from "./news"

/** Why a link didn't work, each with its own words. All but the first are the server's names. */
export const REFUSALS = [
  "elsewhere",
  "link-cancelled",
  "link-over",
  "link-refused",
  "other-phone",
  "too-young",
  "already-on-payzo",
  "another-person",
  "bank-silent",
] as const
export type Refusal = (typeof REFUSALS)[number]

/** Stays on screen when the router asks again, for example after the connection was gone. */
let last: Refusal | undefined
let triedBefore = false
let sending: Promise<Refusal> | undefined

/**
 * Hands the bank's answer to the server. Leads to Home when the account is linked, and answers why if it
 * isn't. An error means that nobody knows, and that another try can help.
 */
export async function finish(queryClient: QueryClient): Promise<Refusal> {
  if ((await whoIsSignedIn()) !== "customer") {
    // On an iPhone, an app on the home screen and Safari don't know each other's sign-in. A link can end only
    // where it began.
    if (takeAnswer()) last = "elsewhere"
    if (last) return last
    throw toHome() // where the sign-in takes its place
  }
  if (last) return last
  await untilUnlocked()
  // Unlocking makes the router ask again, and an answer counts only once.
  sending ??= send(queryClient).finally(() => {
    sending = undefined
  })
  return sending
}

async function send(queryClient: QueryClient): Promise<Refusal> {
  const answer = takeAnswer()
  if (!answer) return "link-over"
  try {
    await finishLink(answer)
  } catch (error) {
    let refusal = refusalOf(error)
    if (refusal === "locked") {
      // The server looks at the lock before anything else, so the answer still counts.
      keepAnswer(answer)
      await untilUnlocked()
      return send(queryClient)
    }
    if (refusal === "link-over" && triedBefore) {
      // The first try may have worked, or not. Home shows which accounts there are.
      tellHome("unsure")
      throw toHome()
    }
    if (refusal === "unknown-bank") refusal = "link-over" // Payzo doesn't reach it any more
    last = REFUSALS.find((name) => name === refusal)
    if (last) return last
    keepAnswer(answer)
    triedBefore = true
    throw error
  }
  await Promise.all(
    [getGetLinkedAccountsQueryKey(), getGetMeQueryKey()].map((queryKey) =>
      queryClient.invalidateQueries({ queryKey }),
    ),
  )
  tellHome("linked")
  throw toHome()
}

/** The lock screen is up as long as this waits: see the route. */
const untilUnlocked = () =>
  new Promise<void>((resolve) => {
    if (!useLock.getState().locked) {
      resolve()
      return
    }
    const stop = useLock.subscribe(({ locked }) => {
      if (locked) return
      stop()
      resolve()
    })
  })

const toHome = () => redirect({ to: "/", replace: true })
