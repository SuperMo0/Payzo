import { Switch } from "@payzo/ui/switch"
import { useState } from "react"
import { useTranslation } from "react-i18next"
import type { NotificationsResponse } from "@/shared/api/generated/model"
import { useChooseNotifications } from "@/shared/api/generated/notifications"
import { useErrorWords } from "@/shared/error-words"
import { useThisPhone } from "@/shared/notifications/use-this-phone"
import "./page-words"

type Choices = Pick<NotificationsResponse, "moneyReceived" | "moneyReturned">

/** What the person hears of, on all their phones. */
export function Kinds({
  now,
  askAgain,
}: {
  now: Choices
  askAgain: () => Promise<unknown>
}) {
  const { t } = useTranslation()
  const wordsFor = useErrorWords()
  const { isOn } = useThisPhone()
  // One after the other, or two quick taps could arrive in the wrong order.
  const choose = useChooseNotifications({
    mutation: { scope: { id: "kinds-of-notifications" } },
  })
  /** What was tapped, until the server has answered. */
  const [wish, setWish] = useState<Choices>()
  const [problem, setProblem] = useState<string>()
  const shown = wish ?? now

  const pick = async (change: Partial<Choices>) => {
    const { moneyReceived, moneyReturned } = { ...shown, ...change }
    const next = { moneyReceived, moneyReturned }
    setWish(next)
    setProblem(undefined)
    try {
      await choose.mutateAsync({ data: next })
      await askAgain()
    } catch (error) {
      setProblem(wordsFor(error))
      void askAgain()
    }
    setWish((last) => (last === next ? undefined : last))
  }

  return (
    <>
      <Switch
        label={t("notify.kinds.received")}
        detail={t("notify.kinds.receivedText")}
        checked={shown.moneyReceived}
        onCheckedChange={(moneyReceived) => void pick({ moneyReceived })}
      />
      <Switch
        label={t("notify.kinds.returned")}
        detail={t("notify.kinds.returnedText")}
        checked={shown.moneyReturned}
        onCheckedChange={(moneyReturned) => void pick({ moneyReturned })}
      />
      {problem ? (
        <p role="alert" className="font-bold text-danger">
          {problem}
        </p>
      ) : null}
      <p className="text-sm text-muted">
        {t("notify.kinds.everywhere")}
        {isOn === false ? ` ${t("notify.kinds.offHere")}` : null}
      </p>
    </>
  )
}
