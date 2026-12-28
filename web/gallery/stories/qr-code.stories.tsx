import { Card } from "@payzo/ui/card"
import { QrCode } from "@payzo/ui/qr-code"
import { useWords } from "./words.ts"

export default { title: "QR code" }

/** A person's code, as Payzo writes it. It leads to nobody. */
const CODE =
  "000201010211266200327efcdaee36324305b71a3990ab0278200122ABEiM0RVZneImaq7zN3u_w5204000053037605802SY5905Payzo6002SY63042B6A"

export const Codes = () => {
  const words = useWords({
    ar: { label: "رمزك", name: "سلمى النجمة الأولى" },
    en: { label: "Your code", name: "سلمى النجمة الأولى" },
  })
  return (
    <div className="p-3">
      <Card className="text-center">
        <QrCode text={CODE} label={words.label} />
        <p className="mt-4 text-2xl font-bold">
          <bdi>{words.name}</bdi>
        </p>
      </Card>
    </div>
  )
}
