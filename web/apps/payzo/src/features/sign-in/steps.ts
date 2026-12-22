import { type QueryClient, queryOptions } from "@tanstack/react-query"
import { redirect } from "@tanstack/react-router"
import { getGetSignInQueryOptions } from "@/shared/api/generated/sign-in"
import type { SignInStep } from "@/shared/api/generated/model"

declare module "@tanstack/react-router" {
  interface HistoryState {
    /** Why somebody is back at the first step without having asked for it. */
    notice?: "startAgain" | "signedOut"
    /** The answer to "Are you 18 or older?", kept so that a reload doesn't ask again. */
    isAdult?: boolean
  }
}

/** How old somebody has to be. */
export const ADULT = "18"

/** The server knows how far a sign-in is, and here is the screen for it. */
export const STEPS = {
  phone: "/sign-in",
  code: "/sign-in/code",
  choosePin: "/sign-in/age",
  verifyPin: "/sign-in/pin",
} as const satisfies Record<SignInStep, string>

/** Only what a person does here changes it, so the server isn't asked again for nothing. */
export const signInQuery = queryOptions({
  ...getGetSignInQueryOptions(),
  staleTime: Infinity,
})

export const currentStep = async (queryClient: QueryClient) =>
  (await queryClient.query(signInQuery)).step

/** Lets nobody see a step's screen unless the server is at that step. */
export async function requireStep(
  step: Exclude<SignInStep, "phone">,
  { context }: { context: { queryClient: QueryClient } },
) {
  const current = await currentStep(context.queryClient)
  if (current === "phone")
    throw redirect({ to: STEPS.phone, state: { notice: "startAgain" } })
  if (current !== step) throw redirect({ to: STEPS[current] })
}
