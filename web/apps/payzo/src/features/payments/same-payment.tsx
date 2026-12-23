import { Button, buttonStyle } from "@payzo/ui/button"
import { useDates } from "@payzo/ui/lib/dates"
import { useLook } from "@payzo/ui/lib/look"
import { minutesAgo } from "@payzo/ui/lib/minutes-ago"
import { List } from "@payzo/ui/list"
import { Sheet } from "@payzo/ui/sheet"
import { Link } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import type { SamePayment } from "@/shared/api/generated/model"
import { recordError } from "@/shared/telemetry/record-error"
import { PaymentRow } from "./payment-row"
import "./pay-words"

type SamePaymentSheetProps = {
  /** The one from before, and whether the server lets somebody pay the same again. */
  same: SamePayment
  /** They don't want to, or closed the question. */
  onNo: () => void
  onYes: () => void
}

/** The same amount to the same person, a moment ago or still on its way. The server says which, and the strong answer is no. */
export function SamePaymentSheet({
  same: { payment, mayPayAgain },
  onNo,
  onYes,
}: SamePaymentSheetProps) {
  const { t } = useTranslation()
  const look = useLook()
  const { day, isToday, when } = useDates(recordError)
  const today = isToday(payment.at)
  return (
    <Sheet
      open
      onOpenChange={(open) => {
        if (!open) onNo()
      }}
      title={
        !mayPayAgain
          ? t("pay.again.wait")
          : today
            ? t("pay.again.justPaid")
            : t("pay.again.paidOn", { day: day(payment.at) })
      }
      description={
        !mayPayAgain
          ? t("pay.again.waitText")
          : t(
              payment.state === "settled"
                ? "pay.again.settled"
                : "pay.again.question",
            )
      }
    >
      <List>
        <PaymentRow
          payment={payment}
          time={today ? minutesAgo(payment.at, look) : when(payment.at)}
          saysAll
          standsOut
        />
      </List>
      <div className="mt-4 grid gap-2">
        {mayPayAgain ? (
          <>
            <Button wide variant="strong" onClick={onNo}>
              {t("pay.again.no")}
            </Button>
            <Button wide variant="secondary" onClick={onYes}>
              {t("pay.again.yes")}
            </Button>
          </>
        ) : (
          <>
            <Link
              to="/activity/$payment"
              params={{ payment: payment.id }}
              className={buttonStyle({ variant: "strong", wide: true })}
            >
              {t("pay.again.open")}
            </Link>
            <Button wide variant="secondary" onClick={onNo}>
              {t("pay.again.change")}
            </Button>
          </>
        )}
      </div>
    </Sheet>
  )
}
