import { Button, IconButton } from "@payzo/ui/button"
import { ArrowLeft, Send } from "lucide-react"
import { useWords } from "./words.ts"

export default { title: "Button" }

export const Buttons = () => {
  const words = useWords({
    ar: {
      primary: "أرسل المال",
      secondary: "شارك الإيصال",
      ghost: "ليس الآن",
      destructive: "أوقف الحساب مؤقتاً",
      busy: "جارٍ الإرسال…",
      disabled: "غير متاح الآن",
      small: "تعديل",
      back: "رجوع",
    },
    en: {
      primary: "Send money",
      secondary: "Share receipt",
      ghost: "Not now",
      destructive: "Freeze account",
      busy: "Sending…",
      disabled: "Not available now",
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
      <Button wide look="secondary">
        {words.secondary}
      </Button>
      <Button wide look="ghost">
        {words.ghost}
      </Button>
      <Button wide look="destructive">
        {words.destructive}
      </Button>
      <Button wide busy>
        {words.busy}
      </Button>
      <Button wide disabled>
        {words.disabled}
      </Button>
      <div className="mt-4 flex items-center gap-3">
        <Button look="secondary">{words.small}</Button>
        <IconButton icon={ArrowLeft} label={words.back} />
      </div>
    </div>
  )
}
