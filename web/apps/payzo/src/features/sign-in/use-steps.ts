import { useQueryClient } from "@tanstack/react-query"
import { useRouter } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import type { SignInResponse } from "@/shared/api/generated/model"
import { recordProblem, refusalOf } from "@/shared/api/problem-of"
import { forgetSession, startSession } from "@/shared/api/session"
import { useErrorWords } from "@/shared/error-words"
import { keepSignUpApproval } from "@/shared/proof/approval"
import { canUsePasskeys } from "@/shared/proof/can-use-passkeys"
import { BotCheckError } from "./bot-check"
import { signInQuery, STEPS } from "./steps"

/** Whether somebody who received a code before gets another one all the same: see `ReceivedCode`. */
export const needsReceivedCode = (error: unknown) =>
  ["too-many-codes", "too-many-wrong-codes"].includes(refusalOf(error) ?? "")

/** Moves through the sign-in, and finds the words for what goes wrong on the way. */
export function useSteps() {
  const queryClient = useQueryClient()
  const router = useRouter()
  const { t } = useTranslation()
  const wordsFor = useErrorWords()

  return {
    /** Shows the screen for the step that the server is at now. */
    goTo: async (signIn: SignInResponse) => {
      queryClient.setQueryData(signInQuery.queryKey, signIn)
      // From the code on, going back leads to the number: a used code can't be typed again.
      const replace = signIn.step !== "code"
      await router.navigate({ to: STEPS[signIn.step], replace })
    },

    /**
     * Signed in. Somebody new has an approval, and is asked whether they want Face ID, if their phone
     * has it.
     */
    finish: async (approval?: string) => {
      const offersFaceId = approval !== undefined && (await canUsePasskeys())
      if (offersFaceId) keepSignUpApproval(approval)
      // The next screen is ready before this one goes, so the bar never leaves its place. If it doesn't arrive, it
      // is asked for again.
      await Promise.allSettled([
        router.loadRouteChunk(router.routesById["/_signed-in"]),
        router.loadRouteChunk(
          router.routesByPath[offersFaceId ? "/me/face-id" : "/"],
        ),
      ])
      startSession()
      await new Promise((resolve) => setTimeout(resolve, 50))
      await (offersFaceId
        ? router.navigate({
            to: "/me/face-id",
            state: { isNew: true },
            replace: true,
          })
        : router.navigate({ to: "/", replace: true }))
      queryClient.removeQueries({ queryKey: signInQuery.queryKey }) // it holds the number
    },

    /**
     * What to say about an error, and what to do next. Says nothing when the server is at another
     * step, because it took too long, or because an answer got lost: then the right screen comes.
     */
    explain: async (error: unknown) => {
      if (refusalOf(error) === "wrong-step") {
        await queryClient.invalidateQueries({
          queryKey: signInQuery.queryKey,
          refetchType: "none",
        })
        forgetSession()
        await router.invalidate()
        return undefined
      }
      if (error instanceof BotCheckError) {
        recordProblem(error)
        return t("refused.bot-check-failed")
      }
      return wordsFor(error)
    },
  }
}
