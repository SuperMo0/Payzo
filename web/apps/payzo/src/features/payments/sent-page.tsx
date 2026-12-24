import { Amount } from "@payzo/ui/amount"
import { useDates } from "@payzo/ui/lib/dates"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Check } from "lucide-react"
import { useLayoutEffect, useRef } from "react"
import { useTranslation } from "react-i18next"
import type { PaymentDetails } from "@/shared/api/generated/model"
import { usePageTitle } from "@/shared/page-title"
import { TestMoneyNote } from "@/shared/test-money-note"
import { recordError } from "@/shared/telemetry/record-error"
import { TopRow } from "@/shared/top-row"
import { Fact, Facts } from "./facts"
import { arrive } from "./movement"
import { Done } from "./outcome-page"
import { ShareReceipt } from "./share-receipt"
import "@/shared/i18n/customer-words"
import "./sent.css"
import "./outcome-words"

/**
 * The only page that is filled with orange, and only for money that has arrived: the server says `completed`. Every other end of
 * a payment has `OutcomePage`.
 */
export function SentPage({ payment }: { payment: PaymentDetails }) {
  const { t } = useTranslation()
  usePageTitle(t("payment.title"))
  const look = useLook()
  const { when } = useDates(recordError)
  const page = useRef<HTMLDivElement>(null)
  useLayoutEffect(() => {
    window.scrollTo(0, 0) // the pad before it can be longer than the screen
    arrive(page.current!)
  }, [])
  const { person, account, at, note, amount } = payment
  return (
    <div ref={page} data-sent className="flex grow flex-col">
      <TopRow end={<TestMoneyNote className="block" />} />
      <div
        data-moves-itself
        data-part="panel"
        className="@container relative flex grow flex-col items-center px-2 pb-2 text-center text-on-brand"
      >
        <span
          data-part="ground"
          aria-hidden
          className="absolute inset-0 rounded-panel border border-transparent bg-brand seat"
        />
        <span
          data-part="money"
          aria-hidden
          className="seated flex items-center justify-center ball-night"
        >
          <Check data-part="check" className="size-1/2" strokeWidth={3} />
        </span>
        <h1 className="relative">{t("outcome.arrived")}</h1>
        <p data-comes className="relative my-auto w-full py-2">
          <Amount amount={amount} large />
        </p>
        <div
          data-comes
          className="relative w-full rounded-field bg-receipt px-4 py-1"
        >
          <Facts>
            <Fact name={t("outcome.facts.to")}>
              <bdi>{person}</bdi>
            </Fact>
            <Fact name={t("outcome.facts.from")}>
              {t("outcome.yours")}
              <bdi className="block font-medium">{account.bank}</bdi>
              <span className="block font-medium">
                {t("home.accounts.short", {
                  digits: inDigits(account.ending, look),
                })}
              </span>
            </Fact>
            <Fact name={t("outcome.facts.when")}>{when(at)}</Fact>
            {note ? (
              <Fact name={t("outcome.facts.note")}>
                <bdi>{note}</bdi>
              </Fact>
            ) : null}
          </Facts>
        </div>
      </div>
      <div
        data-comes
        className="mt-2 flex flex-wrap gap-2 *:not-[p]:min-w-fit *:not-[p]:flex-1"
      >
        <Done />
        <ShareReceipt payment={payment} quiet />
      </div>
    </div>
  )
}
