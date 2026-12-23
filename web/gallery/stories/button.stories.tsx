import { Button, IconButton } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { Field } from "@payzo/ui/field"
import { ArrowLeft, Send } from "lucide-react"
import { type SyntheticEvent, useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Button" }

export const Buttons = () => {
  const words = useWords({
    ar: {
      primary: "أرسل المال",
      strong: "تم",
      secondary: "شارك الإيصال",
      ghost: "ليس الآن",
      destructive: "أوقف الحساب مؤقتاً",
      busy: "جارٍ الإرسال…",
      disabled: "غير متاح الآن",
      notYet: "متابعة",
      small: "تعديل",
      back: "رجوع",
    },
    en: {
      primary: "Send money",
      strong: "Done",
      secondary: "Share receipt",
      ghost: "Not now",
      destructive: "Freeze account",
      busy: "Sending…",
      disabled: "Not available now",
      notYet: "Continue",
      small: "Edit",
      back: "Back",
    },
  })
  return (
    <div className="flex flex-col gap-3 p-6">
      <Button wide>
        <Send aria-hidden />
        {words.primary}
      </Button>
      <Button wide variant="strong">
        {words.strong}
      </Button>
      <Button wide variant="secondary">
        {words.secondary}
      </Button>
      <Button wide variant="ghost">
        {words.ghost}
      </Button>
      <Button wide variant="destructive">
        {words.destructive}
      </Button>
      <Button wide busy>
        {words.busy}
      </Button>
      <Button wide disabled>
        {words.disabled}
      </Button>
      {/* Something is missing. It can be pressed all the same, and then it says what. */}
      <Button wide notYet>
        {words.notYet}
      </Button>
      <div className="mt-4 flex items-center gap-3">
        <Button variant="secondary">{words.small}</Button>
        <IconButton icon={ArrowLeft} label={words.back} />
      </div>
    </div>
  )
}

/** Counts how often the form was sent. While it is on its way, neither a tap nor Enter sends it again. */
export const Sending = () => {
  const [note, setNote] = useState("")
  const [sent, setSent] = useState(0)
  const [sending, setSending] = useState(false)
  const words = useWords({
    ar: { note: "ملاحظة", send: "أرسل", sent: "مرات الإرسال:" },
    en: { note: "Note", send: "Send", sent: "Times sent:" },
  })

  const send = (event: SyntheticEvent) => {
    event.preventDefault()
    setSent((times) => times + 1)
    setSending(true)
    setTimeout(() => {
      setSending(false)
    }, 1500)
  }
  return (
    <form className="flex flex-col gap-3 p-3" onSubmit={send}>
      <Card>
        <Field
          label={words.note}
          value={note}
          onValueChange={setNote}
          hint={`${words.sent} ${sent}`}
        />
      </Card>
      <Button wide type="submit" busy={sending} disabled={!note}>
        {words.send}
      </Button>
    </form>
  )
}
