import { Button, buttonStyle } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { Link } from "@tanstack/react-router"
import { type ReactNode, useState } from "react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import { whatItCan } from "@/shared/notifications/what-it-can"
import { OfferCard } from "@/shared/offer-card"
import "./here-words"
import "./offer-words"
import { hideOffer, useSeen } from "./seen"
import { useSwitchHere } from "./use-switch-here"

/**
 * On Home, for somebody who can get money: offers to say when some arrives. The browser asks only after a tap on it. Whoever puts it
 * away once has it in Me.
 */
export function NotificationsOffer({ howToAdd }: { howToAdd: ReactNode }) {
  const { t } = useTranslation()
  // Home has asked already.
  const accounts = useGetLinkedAccounts({
    query: { refetchOnMount: false, retryOnMount: false },
  })
  const { isOn, isBlocked, busy, problem, change } = useSwitchHere()
  const [wasSeen] = useState(() => useSeen.getState().seen)
  /** What has happened since Home was opened. */
  const [step, setStep] = useState<"start" | "tapped" | "closed">("start")

  const needsApp = whatItCan() === "install-first"
  const saidNo = !needsApp && isBlocked
  const isDone = step === "tapped" && isOn === true
  const isOffered =
    !wasSeen &&
    step !== "closed" &&
    accounts.data !== undefined &&
    accounts.data.length > 0 &&
    isOn === false &&
    (step === "tapped" || !saidNo)

  return (
    <>
      {/* Always in the page, because screen readers only say what appears inside of it. */}
      <div role="status">
        {isDone ? (
          <Card className="mt-3 font-bold">{t("notify.offer.done")}</Card>
        ) : null}
      </div>
      {isOffered ? (
        <OfferCard
          title={t("notify.offer.title")}
          text={t(needsApp ? "notify.here.installFirst" : "notify.offer.text")}
          hide={t("notify.offer.hide")}
          onHide={() => {
            hideOffer()
            setStep("closed")
          }}
        >
          {needsApp ? (
            <div className="grid">{howToAdd}</div>
          ) : saidNo ? (
            <Link
              to="/me/notifications"
              className={buttonStyle({ variant: "secondary" })}
            >
              {t("notify.offer.allow")}
            </Link>
          ) : (
            <Button
              variant="secondary"
              busy={busy}
              onClick={() => {
                setStep("tapped")
                change(true)
              }}
            >
              {t("notify.here.turnOn")}
            </Button>
          )}
          {saidNo || problem ? (
            <p role="alert" className="mt-2 text-sm font-bold text-danger">
              {saidNo ? t("notify.here.blocked") : problem}
            </p>
          ) : null}
        </OfferCard>
      ) : null}
    </>
  )
}
