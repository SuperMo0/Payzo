import { Button } from "@payzo/ui/button"
import { useDates } from "@payzo/ui/lib/dates"
import { currencySign, formatAmount } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Sheet } from "@payzo/ui/sheet"
import { Download, Share } from "lucide-react"
import { useEffect, useEffectEvent, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import type { PaymentDetails } from "@/shared/api/generated/model"
import { useMoney } from "@/shared/money"
import { canShare, fileOf, sharePicture } from "@/shared/picture"
import { recordError } from "@/shared/telemetry/record-error"
import { drawReceipt, type Receipt } from "./receipt"
import "./outcome-words"

const FILE = "payzo.png"

type ReceiptProps = { payment: PaymentDetails; payer: string }

/** Shows the picture that goes to somebody else, exactly as they get it, and shares it. */
export function ReceiptSheet({
  onClose,
  ...receipt
}: ReceiptProps & { onClose: () => void }) {
  const { t } = useTranslation()
  return (
    <Sheet
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
      title={t("receipt.title")}
    >
      <Preview {...receipt} />
    </Sheet>
  )
}

function Preview({ payment, payer }: ReceiptProps) {
  const { t } = useTranslation()
  const receipt = useReceipt(payment, payer)
  const canvas = useRef<HTMLCanvasElement>(null)
  /** Ready before the tap: a browser lets a page share only right after one. */
  const [file, setFile] = useState<File>()
  const [failed, setFailed] = useState(false)

  const draw = async () => {
    try {
      await drawReceipt(canvas.current!, receipt)
      setFile(await fileOf(canvas.current!, FILE))
    } catch (error) {
      recordError(error)
      setFailed(true)
    }
  }
  const drawFirst = useEffectEvent(draw)
  useEffect(() => void drawFirst(), [])

  const isShareable = !!file && canShare(file)
  const share = async () => {
    setFailed(false)
    if (!file) return draw() // it failed before
    try {
      await sharePicture(file)
    } catch (error) {
      recordError(error)
      setFailed(true)
    }
  }

  return (
    <>
      <canvas
        ref={canvas}
        role="img"
        aria-label={inWords(receipt)}
        className="w-full rounded-field border border-line"
      />
      <p className="mt-3 px-1 text-sm text-muted">{t("receipt.hidden")}</p>
      {failed ? (
        <p role="alert" className="mt-2 px-1 font-bold text-danger">
          {t("receipt.failed")}
        </p>
      ) : null}
      <Button wide className="mt-4" onClick={() => void share()}>
        {isShareable ? <Share aria-hidden /> : <Download aria-hidden />}
        {t(isShareable ? "receipt.share" : "receipt.save")}
      </Button>
    </>
  )
}

/** Everything on it. Not the note, and nothing about a bank: it goes to people whom that is no business of. */
function useReceipt(
  { person, amount, at, number, state }: PaymentDetails,
  payer: string,
): Receipt {
  const { t } = useTranslation()
  const look = useLook()
  const { date } = useDates(recordError)
  const isTest = useMoney(({ isTest }) => isTest)
  const hasArrived = state === "completed"
  return {
    language: look.language,
    testMoney: isTest ? t("receipt.test") : undefined,
    title: t(hasArrived ? "receipt.paid" : "receipt.settled"),
    // Whoever gets it hasn't seen the page beside it, which says so too.
    caveat: hasArrived ? undefined : t("receipt.unconfirmed"),
    hasArrived,
    amount: {
      number: formatAmount(amount, look).number,
      sign: currencySign(look),
    },
    lines: [
      { name: t("outcome.facts.to"), value: person },
      { name: t("outcome.facts.from"), value: payer },
      { name: t("outcome.facts.when"), value: date(at) },
      {
        name: t("outcome.facts.number"),
        value: (number.match(/.{1,16}/g) ?? []).map((half) =>
          half.replace(/.{4}(?=.)/g, "$& "),
        ),
        isCode: true,
      },
    ].filter(({ value }) => value.length > 0), // a time that makes no sense is left out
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
