import { Amount } from "@payzo/ui/amount"
import { useDates } from "@payzo/ui/lib/dates"
import { useLocation } from "@tanstack/react-router"
import { ArrowDown } from "lucide-react"
import { useTranslation } from "react-i18next"
import type { PaymentDetails } from "@/shared/api/generated/model"
import { usePageTitle } from "@/shared/page-title"
import { recordError } from "@/shared/telemetry/record-error"
import { TopRow } from "@/shared/top-row"
import { takeFirstLook, sitDown } from "./arrived-movement"
import { Fact, Facts, MyAccount, PaymentNumber } from "./facts"
import { growPanel } from "./list-movement"
import { SeatedPage } from "./seated-page"
import "@/shared/i18n/customer-words"
import "./outcome-words"
import "./payment-words"

/** More letters than this take several lines, and are smaller. */
const MOST_LETTERS = 20

type ArrivedPageProps = {
  payment: PaymentDetails
  back: "/" | "/receive" | "/activity"
  /** It has arrived while somebody was looking at it. */
  isNow: boolean
}

/** Somebody has got money, and it is in their account. It is the same page as after sending, in light blue. */
export function ArrivedPage({ payment, back, isNow }: ArrivedPageProps) {
  const { t } = useTranslation()
  usePageTitle(t("payment.title"))
  const { when } = useDates(recordError)
  const location = useLocation()
  const { person, account, at, note, number, amount } = payment
  return (
    <SeatedPage
      of="got"
      top={<TopRow back={back} />}
      sign={ArrowDown}
      title={
        <h1
          data-is-long={person.length > MOST_LETTERS ? "" : undefined}
          className="relative max-w-full"
        >
          <span className="block text-lg font-medium text-muted">
            {t("outcome.arrivedFrom")}
          </span>{" "}
          <bdi>{person}</bdi>
        </h1>
      }
      amount={<Amount amount={amount} flow="in" large />}
      details={
        <Facts>
          <Fact name={t("outcome.facts.to")}>
            <MyAccount account={account} />
          </Fact>
          <Fact name={t("outcome.facts.when")}>{when(at)}</Fact>
          {note ? (
            <Fact name={t("outcome.facts.sendersNote")}>
              <bdi>{note}</bdi>
            </Fact>
          ) : null}
          <Fact name={t("outcome.facts.number")}>
            <PaymentNumber number={number} />
          </Fact>
        </Facts>
      }
      onCome={(page) => {
        // The page before this one is gone, and with it the link that the keyboard was on.
        if (isNow && document.activeElement === document.body)
          document.querySelector("main")?.focus({ preventScroll: true })
        if (isNow || takeFirstLook(location)) sitDown(page)
        else growPanel(page.querySelector("[data-part=panel]"))
      }}
    />
  )
}
