import { Button } from "@payzo/ui/button"
import { Share } from "lucide-react"
import { lazy, Suspense, useState } from "react"
import { useTranslation } from "react-i18next"
import type { PaymentDetails } from "@/shared/api/generated/model"
import "./outcome-words"

const ReceiptSheet = lazy(async () => ({
  default: (await import("./receipt-sheet")).ReceiptSheet,
}))

/**
 * A receipt proves that somebody paid. So there is one only for money that has arrived or has left the bank, and only if the
 * server can say who paid: for a payment that somebody has changed in the database it can't.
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
  const [open, setOpen] = useState(false)
  const { payer } = payment
  if (payer === null) return null
  return (
    <>
      <Button
        wide
        variant={quiet ? "secondary" : "strong"}
        onClick={() => {
          setOpen(true)
        }}
      >
        <Share aria-hidden />
        {t("outcome.do.receipt")}
      </Button>
      {open ? (
        <Suspense>
          <ReceiptSheet
            payment={payment}
            payer={payer}
            onClose={() => {
              setOpen(false)
            }}
          />
        </Suspense>
      ) : null}
    </>
  )
}
