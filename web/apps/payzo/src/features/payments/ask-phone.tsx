import { Button } from "@payzo/ui/button"
import { WaitingDots } from "@payzo/ui/loading"
import { ScanFace } from "lucide-react"
import { type ReactNode, useEffect, useId, useRef } from "react"
import { useTranslation } from "react-i18next"
import "./pay-words"

/** Everything that somebody approves, and one button that asks the phone. The PIN is one tap away. */
export function AskPhone({
  summary,
  says,
  isAsking,
  waitingFor,
  onAsk,
  onPin,
}: {
  summary: ReactNode
  /** What went wrong. */
  says: string | undefined
  /** The phone is asking the person. */
  isAsking: boolean
  /** The phone has signed, and now somebody else answers. */
  waitingFor: string | undefined
  onAsk: () => void
  onPin: () => void
}) {
  const { t } = useTranslation()
  const [summaryId, problemId] = [useId(), useId()]
  const all = useRef<HTMLDivElement>(null)
  const isWaiting = !!waitingFor
  // It takes the place of another screen, and later the buttons go. A keyboard and a screen reader go on from here each time.
  useEffect(() => {
    all.current?.focus({ preventScroll: true })
  }, [isWaiting])
  return (
    <div
      ref={all}
      role="group"
      tabIndex={-1}
      data-autofocus
      aria-label={t("pay.approve.title")}
      // While somebody else answers, only that is read out, and not the whole payment again.
      aria-describedby={isWaiting ? undefined : `${summaryId} ${problemId}`}
      className="flex grow flex-col gap-2 outline-none"
    >
      <div
        data-slot="panel"
        className="flex grow flex-col items-center justify-center rounded-panel panel p-5 text-center lowest:p-3"
      >
        <div id={summaryId} className="contents">
          {summary}
        </div>
        {/* Two lines are kept free for it, so that neither the payment nor the buttons move. */}
        <div
          id={problemId}
          className="mt-3 min-h-[2lh] max-w-full lowest:empty:hidden"
        >
          {says ? (
            <p role="alert" className="font-bold text-danger">
              {says}
            </p>
          ) : null}
        </div>
      </div>
      <div className="grid items-center">
        <div
          className={`col-start-1 row-start-1 grid gap-2 ${isWaiting ? "invisible" : ""}`}
        >
          <Button wide busy={isAsking} onClick={onAsk}>
            {isAsking ? null : <ScanFace aria-hidden />}
            {t("pay.approve.byPhone")}
          </Button>
          <Button wide variant="secondary" onClick={onPin}>
            {t("pay.approve.byPin")}
          </Button>
        </div>
        <div className="col-start-1 row-start-1 justify-self-center text-center">
          {/* It stays while its words change, because screen readers only say what appears inside of such a place. */}
          <p role="status">{waitingFor}</p>
          {isWaiting ? (
            <div aria-hidden className="mt-4">
              <WaitingDots />
            </div>
          ) : null}
        </div>
      </div>
    </div>
  )
}
