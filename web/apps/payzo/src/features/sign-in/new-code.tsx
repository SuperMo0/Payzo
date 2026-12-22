import { Button } from "@payzo/ui/button"
import { countdownText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useCountdown } from "@mantine/hooks"
import { useQuery, useQueryClient } from "@tanstack/react-query"
import { lazy, Suspense, useState } from "react"
import { useTranslation } from "react-i18next"
import { useAskForNewCode } from "@/shared/api/generated/sign-in"
import { refusalOf } from "@/shared/api/problem-of"
import { askWithBotCheck } from "./bot-check"
import { signInQuery } from "./steps"
import { needsReceivedCode, useSteps } from "./use-steps"

const ReceivedCode = lazy(() =>
  import("./received-code").then(({ ReceivedCode }) => ({
    default: ReceivedCode,
  })),
)

/** For a code that didn't arrive. The server says how long to wait before asking for another one. */
export function NewCode({ onSent }: { onSent: () => void }) {
  const { t } = useTranslation()
  const look = useLook()
  const queryClient = useQueryClient()
  const { data: signIn, dataUpdatedAt } = useQuery(signInQuery)
  const { count } = useCountdown({
    targetDate: dataUpdatedAt + (signIn?.resendInSeconds ?? 0) * 1000,
  })
  const secondsLeft = Math.ceil(count / 1000)
  const { explain } = useSteps()
  const askForNewCode = useAskForNewCode()
  const [asking, setAsking] = useState(false)
  const [error, setError] = useState<string>()
  const [showReceivedCode, setShowReceivedCode] = useState(false)

  /** Answers what is wrong with the received code, if that is the problem. */
  const ask = async (receivedCode?: string) => {
    setAsking(true)
    setError(undefined)
    try {
      const signIn = await askWithBotCheck((botCheck) =>
        askForNewCode.mutateAsync({ data: { botCheck, receivedCode } }),
      )
      queryClient.setQueryData(signInQuery.queryKey, signIn)
      setShowReceivedCode(false)
      // Nothing was sent if another tab had just asked. The screen then shows how long to wait.
      if (signIn.codeWasSent) onSent()
      return undefined
    } catch (error) {
      const words = await explain(error)
      if (refusalOf(error) === "wrong-received-code") return words
      setError(words)
      if (needsReceivedCode(error)) setShowReceivedCode(true)
      return undefined
    } finally {
      setAsking(false)
    }
  }

  return (
    <div className="mt-4 flex flex-col items-center gap-2 text-center text-sm">
      {secondsLeft > 0 ? (
        <p className="text-muted">
          {t("signIn.code.newIn", { time: countdownText(secondsLeft, look) })}
        </p>
      ) : (
        <Button variant="ghost" busy={asking} onClick={() => void ask()}>
          {t("signIn.code.new")}
        </Button>
      )}
      {/* Always there, because a screen reader only notices words that change. */}
      <p role="status">
        {askForNewCode.data?.codeWasSent ? t("signIn.code.newSent") : null}
      </p>
      {error ? (
        <p role="alert" className="text-danger">
          {error}
        </p>
      ) : null}
      {showReceivedCode ? (
        <Suspense>
          <ReceivedCode onSend={ask} />
        </Suspense>
      ) : null}
    </div>
  )
}
