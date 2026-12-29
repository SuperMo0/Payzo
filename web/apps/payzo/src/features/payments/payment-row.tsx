import { Amount } from "@payzo/ui/amount"
import { amountText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { ListRow, Tile } from "@payzo/ui/list"
import {
  ArrowDownLeft,
  ArrowUpRight,
  Clock,
  Ellipsis,
  type LucideIcon,
  OctagonAlert,
  Undo2,
  X,
} from "lucide-react"
import type { ReactElement } from "react"
import { useTranslation } from "react-i18next"
import type { PaymentResponse } from "@/shared/api/generated/model"
import { hasMoved, isOpen, type Kind, kindOf } from "./kind"
import "./payment-words"

const SIGNS: Record<Kind, LucideIcon> = {
  sending: Ellipsis,
  checking: Ellipsis,
  asking: Ellipsis,
  settled: Clock,
  late: Clock,
  coming: Clock,
  refused: X,
  returned: Undo2,
  partBack: Undo2,
  lost: Undo2,
  partLeft: Undo2,
  allLeft: Undo2,
  stopped: OctagonAlert,
  completed: ArrowUpRight,
  received: ArrowDownLeft,
}

type PaymentRowProps = {
  payment: PaymentResponse
  /** When it was, in the words that fit the list. */
  time: string
  /** Also what goes without saying in a list: that it has arrived, and when it began if it isn't finished. */
  saysAll?: boolean
  /** What a tap opens. */
  render?: ReactElement
  standsOut?: boolean
}

/** A payment in a list. */
export function PaymentRow({
  payment,
  time,
  saysAll = false,
  ...row
}: PaymentRowProps) {
  const { t } = useTranslation()
  const look = useLook()
  const kind = kindOf(payment)
  const { person, note, amount, amountBack } = payment
  const isDone = kind === "completed" || kind === "received"
  return (
    <ListRow
      {...row}
      start={<Tile icon={SIGNS[kind]} />}
      title={<bdi>{person}</bdi>}
      wideDetail
      detail={
        <span className="@container flex flex-wrap gap-x-2">
          {isDone && !saysAll ? null : (
            <b className="font-bold text-ink">
              {t(`payment.state.${kind}`, {
                amount: amountText(amountBack ? amount - amountBack : 0, look),
              })}
            </b>
          )}
          {isOpen(payment) && !saysAll ? null : <span>{time}</span>}
          {isDone && note && !saysAll ? (
            // Only where a few words of it fit beside the time. The payment's page has all of it.
            <bdi className="hidden min-w-0 flex-1 truncate @min-[15em]:block">
              {note}
            </bdi>
          ) : null}
        </span>
      }
      end={<PaymentAmount kind={kind} amount={amount} />}
    />
  )
}

function PaymentAmount({ kind, amount }: { kind: Kind; amount: number }) {
  if (!hasMoved(kind))
    return (
      <span className="text-muted">
        <Amount wraps amount={amount} />
      </span>
    )
  if (kind === "received")
    return (
      <span className="-me-2 inline-block rounded-inner bg-control px-2 py-1">
        <Amount wraps amount={amount} flow="in" />
      </span>
    )
  return (
    <Amount
      wraps
      amount={amount}
      flow={kind === "coming" || kind === "partLeft" ? "in" : "out"}
    />
  )
}
