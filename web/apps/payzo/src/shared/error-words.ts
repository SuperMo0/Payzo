import { waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useTranslation } from "react-i18next"
import { recordProblem, refusalOf } from "./api/problem-of"
import { ServerError } from "./api/send"

/** The server's refusals that a person can do something about. */
const EXPLAINED = [
  "invalid-phone",
  "number-without-telegram",
  "too-many-codes",
  "too-many-wrong-codes",
  "too-many-codes-from-here",
  "wrong-received-code",
  "code-not-sent",
  "sign-up-paused",
  "bot-check-failed",
  "wrong-code",
  "unusable-code",
  "obvious-pin",
  "wrong-pin",
  "too-many-pins",
  "sign-in-again",
  "no-passkey",
  "wrong-passkey",
  "challenge-over",
  "approval-needed",
  "too-many-intents",
  "too-many-underway",
  "payment-underway",
  "recipient-changed",
  "bank-without-payments",
] as const

/** Finds the words for an error, and for what to do next. Everything unexpected is also recorded. */
export function useErrorWords() {
  const { t } = useTranslation()
  const look = useLook()

  return (error: unknown) => {
    const refusal = refusalOf(error)
    const explained = EXPLAINED.find((name) => name === refusal)
    if (explained) {
      const seconds =
        error instanceof ServerError ? error.retryAfterSeconds : undefined
      return t(`refused.${explained}`, { wait: waitText(seconds ?? 60, look) })
    }
    const problem = recordProblem(error)
    return `${t(`error.${problem}.title`, { ns: "ui" })}. ${t(`error.${problem}.whatToDo`, { ns: "ui" })}`
  }
}
