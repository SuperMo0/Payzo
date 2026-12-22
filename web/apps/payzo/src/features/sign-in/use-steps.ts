import { waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useQueryClient } from "@tanstack/react-query"
import { useRouter } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import type {
  SessionResponse,
  SignInResponse,
} from "@/shared/api/generated/model"
import { recordProblem, refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { forgetSession, startSession } from "@/shared/api/session"
import { signInQuery, STEPS } from "./steps"

/** The server's refusals that these screens have words for. */
const EXPLAINED = [
  "invalid-phone",
  "too-many-codes",
  "wrong-code",
  "unusable-code",
  "obvious-pin",
  "wrong-pin",
  "too-many-pins",
] as const

/** Moves through the sign-in, and finds the words for what goes wrong on the way. */
export function useSteps() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const router = useRouter()
  const look = useLook()

  return {
    /** Shows the screen for the step that the server is at now. */
    goTo: async (signIn: SignInResponse) => {
      queryClient.setQueryData(signInQuery.queryKey, signIn)
      // From the code on, going back leads to the number: a used code can't be typed again.
      const replace = signIn.step !== "code"
      await router.navigate({ to: STEPS[signIn.step], replace })
    },

    /** Signed in. */
    finish: async (session: SessionResponse) => {
      startSession(session)
      await router.navigate({ to: "/", replace: true })
      queryClient.removeQueries({ queryKey: signInQuery.queryKey }) // it holds the number
    },

    /**
     * What to say about an error, and what to do next. Says nothing when the server is at another
     * step, because it took too long, or because an answer got lost: then the right screen comes.
     */
    explain: async (error: unknown) => {
      const refusal = refusalOf(error)
      if (refusal === "wrong-step") {
        await queryClient.invalidateQueries({
          queryKey: signInQuery.queryKey,
          refetchType: "none",
        })
        forgetSession()
        await router.invalidate()
        return undefined
      }

      const explained = EXPLAINED.find((name) => name === refusal)
      if (explained) {
        const seconds =
          error instanceof ServerError ? error.retryAfterSeconds : undefined
        return t(`signIn.refused.${explained}`, {
          wait: waitText(seconds ?? 60, look),
        })
      }
      const problem = recordProblem(error)
      return `${t(`error.${problem}.title`, { ns: "ui" })}. ${t(`error.${problem}.whatToDo`, { ns: "ui" })}`
    },
  }
}
