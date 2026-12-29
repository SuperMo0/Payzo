import { Button } from "@payzo/ui/button"
import { Share } from "lucide-react"
import { useTranslation } from "react-i18next"
import type { PaymentDetails } from "@/shared/api/generated/model"
import { useLatePart } from "@/shared/late-part"
import "./outcome-words"

/**
 * A receipt proves that somebody paid. So there is one only for money that has arrived or has left the bank, and only if the
 * server can say who paid: for a payment that somebody has changed in the database it can't. If a part came back later, it says so.
 */
export function ShareReceipt({
  payment,
  quiet = false,
}: {
  payment: PaymentDetails
  /** Another button is the strong one. */
  quiet?: boolean
}) {
  const { t } = useTranslation()
  const sheet = useLatePart(() => import("./receipt-sheet"))
  const { payer } = payment
  if (payer === null) return null
  return (
    <>
      <Button
        wide
        variant={quiet ? "secondary" : "strong"}
        busy={sheet.isComing}
        onClick={sheet.open}
      >
        <Share aria-hidden />
        {t("outcome.do.receipt")}
      </Button>
      {sheet.hasFailed ? (
        <p
          role="alert"
          className="order-last w-full px-2 text-center font-bold text-danger"
        >
          {t("error.unreachable.whatToDo", { ns: "ui" })}
        </p>
      ) : null}
      {sheet.part ? (
        <sheet.part.ReceiptSheet
          payment={payment}
          payer={payer}
          onClose={sheet.close}
        />
      ) : null}
    </>
  )
}
