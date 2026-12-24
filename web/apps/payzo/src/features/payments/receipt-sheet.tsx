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
      const picture = await new Promise<Blob | null>((done) => {
        canvas.current?.toBlob(done, "image/png")
      })
      if (!picture) throw new Error("The browser made no picture")
      setFile(new File([picture], FILE, { type: picture.type }))
    } catch (error) {
      recordError(error)
      setFailed(true)
    }
  }
  const drawFirst = useEffectEvent(draw)
  useEffect(() => void drawFirst(), [])

  const canShare = !!file && canShareFiles(file)
  const share = async () => {
    setFailed(false)
    if (!file) return draw() // it failed before
    try {
      if (canShare) await navigator.share({ files: [file] })
      else save(file)
    } catch (error) {
      if (error instanceof DOMException && error.name === "AbortError") return // they changed their mind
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
        {canShare ? <Share aria-hidden /> : <Download aria-hidden />}
        {t(canShare ? "receipt.share" : "receipt.save")}
      </Button>
    </>
  )
}

/** Not in every browser, although the types say so. */
function canShareFiles(file: File) {
  const { canShare } = navigator as Partial<Navigator>
  return canShare?.call(navigator, { files: [file] }) ?? false
}

/** For a browser that has nothing to share with, such as one on a computer. */
function save(file: File) {
  const link = document.createElement("a")
  link.href = URL.createObjectURL(file)
  link.download = file.name
  link.click()
  // The browser has begun to save it by then.
  setTimeout(() => {
    URL.revokeObjectURL(link.href)
  }, 10_000)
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
