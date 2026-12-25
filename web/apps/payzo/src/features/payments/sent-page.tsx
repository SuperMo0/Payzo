import { Amount } from "@payzo/ui/amount"
import { useDates } from "@payzo/ui/lib/dates"
import { Check } from "lucide-react"
import { useTranslation } from "react-i18next"
import type { PaymentDetails } from "@/shared/api/generated/model"
import { usePageTitle } from "@/shared/page-title"
import { TestMoneyNote } from "@/shared/test-money-note"
import { recordError } from "@/shared/telemetry/record-error"
import { TopRow } from "@/shared/top-row"
import { Fact, Facts, MyAccount } from "./facts"
import { arrive } from "./movement"
import { Done } from "./outcome-page"
import { SeatedPage } from "./seated-page"
import { ShareReceipt } from "./share-receipt"
import "@/shared/i18n/customer-words"
import "./outcome-words"

/** The only page that is filled with orange: somebody has just sent money, and it has arrived. */
export function SentPage({ payment }: { payment: PaymentDetails }) {
  const { t } = useTranslation()
  usePageTitle(t("payment.title"))
  const { when } = useDates(recordError)
  const { person, account, at, note, amount } = payment
  return (
    <SeatedPage
      of="sent"
      top={<TopRow end={<TestMoneyNote className="block" />} />}
      sign={Check}
      title={<h1 className="relative">{t("outcome.arrived")}</h1>}
      amount={<Amount amount={amount} large />}
      details={
        <Facts>
          <Fact name={t("outcome.facts.to")}>
            <bdi>{person}</bdi>
          </Fact>
          <Fact name={t("outcome.facts.from")}>
            <MyAccount account={account} />
          </Fact>
          <Fact name={t("outcome.facts.when")}>{when(at)}</Fact>
          {note ? (
            <Fact name={t("outcome.facts.note")}>
              <bdi>{note}</bdi>
            </Fact>
          ) : null}
        </Facts>
      }
      buttons={
        <>
          <Done />
          <ShareReceipt payment={payment} quiet />
        </>
      }
      onCome={(page) => {
        window.scrollTo(0, 0) // the pad before it can be longer than the screen
        arrive(page)
      }}
    />
  )
}
