import type { QueryClient } from "@tanstack/react-query"
import { redirect } from "@tanstack/react-router"
import { finishLink } from "@/shared/api/generated/bank-links"
import { getGetLinkedAccountsQueryKey } from "@/shared/api/generated/linked-accounts"
import { getGetMeQueryKey } from "@/shared/api/generated/me"
import { refusalOf } from "@/shared/api/problem-of"
import { whoIsSignedIn } from "@/shared/api/session"
import { keepAnswer, takeAnswer } from "./answer"

declare module "@tanstack/react-router" {
  interface HistoryState {
    /** What has just happened, for Home to say. */
    news?: "linked"
  }
}

/** Why a link didn't work, each with its own words. All but the first are the server's names. */
export const REFUSALS = [
  "elsewhere",
  "link-cancelled",
  "link-over",
  "link-refused",
  "other-phone",
  "too-young",
  "already-on-payzo",
  "bank-silent",
] as const
export type Refusal = (typeof REFUSALS)[number]

/** Stays on screen when the router asks again, for example after the connection was gone. */
let last: Refusal | undefined
let triedBefore = false

/**
 * Hands the bank's answer to the server. Leads to Home when the account is linked, and answers why if it
 * isn't. An error means that nobody knows, and that another try can help.
 */
export async function finish(queryClient: QueryClient): Promise<Refusal> {
  const isHere = (await whoIsSignedIn()) === "customer"
  const answer = takeAnswer()
  // On an iPhone, an app on the home screen and Safari don't know each other's sign-in. A link can end only
  // where it began.
  if (answer && !isHere) last = "elsewhere"
  if (last) return last
  if (!isHere) throw toHome() // where the sign-in takes its place
  if (!answer) return "link-over"
  try {
    await finishLink(answer)
  } catch (error) {
    const refusal = refusalOf(error)
    if (refusal === "link-over" && triedBefore) throw toHome() // the first try may have worked, and Home knows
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
  throw toHome("linked")
}

const toHome = (news?: "linked") =>
  redirect({ to: "/", replace: true, state: { news } })
