import { Button } from "@payzo/ui/button"
import { useDates } from "@payzo/ui/lib/dates"
import { currencySign, formatAmount } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Sheet } from "@payzo/ui/sheet"
import { Download, Share } from "lucide-react"
import { useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import type { PaymentDetails } from "@/shared/api/generated/model"
import { useMoney } from "@/shared/money"
import { canShare, fileOf } from "@/shared/picture"
import { recordError } from "@/shared/telemetry/record-error"
import { usePicture } from "@/shared/use-picture"
import { kindOfMine } from "./kind"
import { drawReceipt, type Receipt } from "./receipt"
import { useTitle } from "./use-title"
import "./outcome-words"

const FILE = "payzo.png"

type ReceiptProps = { payment: PaymentDetails; payer: string }

/** Shows the picture that goes to somebody else, exactly as they get it, and shares it. */
export function ReceiptSheet({
  onClose,
  ...receipt
}: ReceiptProps & { onClose: () => void }) {
  const { t } = useTranslation()
  const titleOf = useTitle()
  const { payment } = receipt
  const [firstChange] = useState(payment.changedAt)
  return (
    <Sheet
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
      title={t("receipt.title")}
    >
      <Preview {...receipt} />
      {/* For whoever listens: a part can come back meanwhile, and nobody hears the page behind this. */}
      <p role="status" className="sr-only">
        {payment.changedAt === firstChange
          ? null
          : titleOf(kindOfMine(payment), payment)}
      </p>
    </Sheet>
  )
}

function Preview({ payment, payer }: ReceiptProps) {
  const { t } = useTranslation()
  const receipt = useReceipt(payment, payer)
  const canvas = useRef<HTMLCanvasElement>(null)
  const { share, isBusy, hasFailed } = usePicture(async () => {
    await drawReceipt(canvas.current!, receipt)
    return fileOf(canvas.current!, FILE)
  }, payment.changedAt)
  const isShareable = canShare()

  return (
    <>
      <canvas
        ref={canvas}
        role="img"
        aria-label={inWords(receipt)}
        className="w-full rounded-field border border-line"
      />
      <p className="mt-3 px-1 text-sm text-muted">{t("receipt.hidden")}</p>
      {hasFailed ? (
        <p role="alert" className="mt-2 px-1 font-bold text-danger">
          {t("receipt.failed")}
        </p>
      ) : null}
      <Button wide className="mt-4" busy={isBusy} onClick={() => void share()}>
        {isBusy ? null : isShareable ? (
          <Share aria-hidden />
        ) : (
          <Download aria-hidden />
        )}
        {t(isShareable ? "receipt.share" : "receipt.save")}
      </Button>
    </>
  )
}

/** Everything on it. Not the note, and nothing about a bank: it goes to people whom that is no business of. */
function useReceipt(
  { person, amount, amountBack, at, backAt, number, state }: PaymentDetails,
  payer: string,
): Receipt {
  const { t } = useTranslation()
  const look = useLook()
  const { date } = useDates(recordError)
  const isTest = useMoney(({ isTest }) => isTest)
  const amountOf = (amount: number) => ({
    number: formatAmount(amount, look).number,
    sign: currencySign(look),
  })
  const isCompleted = state === "completed"
  /** It had arrived, and that alone isn't the whole truth any more. If all of it came back, there is no receipt. */
  const back = isCompleted && amountBack ? amountOf(amountBack) : undefined
  /** The last time. It can have come back in several parts, and the sum is of all of them. */
  const last = back && date(backAt ?? "")
  return {
    language: look.language,
    testMoney: isTest ? t("receipt.test") : undefined,
    title: t(
      back
        ? "receipt.partBack"
        : isCompleted
          ? "receipt.paid"
          : "receipt.settled",
    ),
    // Whoever gets it hasn't seen the page beside it, which says so too.
    caveat: back
      ? t("receipt.hadArrived")
      : isCompleted
        ? undefined
        : t("receipt.unconfirmed"),
    hasArrived: isCompleted && !back,
    amount: amountOf(amount),
    lines: [
      { name: t("outcome.facts.to"), value: person },
      { name: t("outcome.facts.from"), value: payer },
      { name: t("outcome.facts.when"), value: date(at) },
      {
        name: t("receipt.back"),
        value: back
          ? [
              `${back.number} ${back.sign}`,
              ...(last ? [t("receipt.until", { date: last })] : []),
            ]
          : [],
      },
      {
        name: t("outcome.facts.number"),
        value: (number.match(/.{1,16}/g) ?? []).map((half) =>
          half.replace(/.{4}(?=.)/g, "$& "),
        ),
        isCode: true,
      },
    ].filter(({ value }) => value.length > 0), // such as a time that makes no sense, or what came back if nothing did
  }
}

/** The same for somebody who can't see the picture. */
const inWords = ({ testMoney, title, caveat, amount, lines }: Receipt) =>
  [
    testMoney,
    title,
    caveat,
    `${amount.number} ${amount.sign}`,
    ...lines.map(({ name, value }) => `${name}: ${[value].flat().join(" ")}`),
  ]
    .filter((some) => some !== undefined)
    .map((some) => some.replace(/\.$/, ""))
    .join(". ")
