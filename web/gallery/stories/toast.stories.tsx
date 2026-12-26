import { Button } from "@payzo/ui/button"
import { showMoney, showToast, Toaster } from "@payzo/ui/toast"
import { ArrowDownLeft, Clock } from "lucide-react"
import { useWords } from "./words.ts"

export default { title: "Toast" }

export const Toasts = () => {
  const words = useWords({
    ar: {
      copied: "نُسخ رقم العملية",
      failed: "لم يُحفظ التغيير. حاول مرة أخرى.",
      success: "أظهر رسالة نجاح",
      danger: "أظهر رسالة خطأ",
    },
    en: {
      copied: "Payment number copied",
      failed: "The change wasn’t saved. Try again.",
      success: "Show a success message",
      danger: "Show an error message",
    },
  })
  return (
    <div className="flex min-h-dvh flex-col justify-center gap-3 p-6">
      <Button
        variant="secondary"
        onClick={() => {
          showToast({ text: words.copied })
        }}
      >
        {words.success}
      </Button>
      <Button
        variant="secondary"
        onClick={() => {
          showToast({ tone: "danger", text: words.failed })
        }}
      >
        {words.danger}
      </Button>
      <Toaster />
    </div>
  )
}

/** Money that comes while somebody looks at another screen. A tap on it opens the page, which is only counted here. */
export const Money = () => {
  const words = useWords({
    ar: {
      person: "عبد الرحمن محمد نور الدين الحسيني",
      here: "وصلتك",
      coming: "في الطريق إليك. بنكك يضيفها الآن.",
      more: "وحركة أخرى",
      note: "أموال تجريبية",
      showHere: "وصل مال",
      showComing: "مال في الطريق",
    },
    en: {
      person: "Abdulrahman Mohammad Al-Husseini",
      here: "You got it",
      coming: "On its way to you. Your bank is adding it now.",
      more: "and one more payment",
      note: "Test money",
      showHere: "Money has arrived",
      showComing: "Money is on its way",
    },
  })
  const common = {
    person: words.person,
    note: words.note,
    flow: "in",
    href: "#",
    onOpen: () => undefined,
  } as const
  return (
    <div className="flex min-h-dvh flex-col justify-end gap-3 p-6">
      <Button
        variant="secondary"
        onClick={() => {
          showMoney({
            ...common,
            icon: ArrowDownLeft,
            isHere: true,
            says: words.here,
            more: words.more,
            amount: 1_234_567_890,
          })
        }}
      >
        {words.showHere}
      </Button>
      <Button
        variant="secondary"
        onClick={() => {
          showMoney({
            ...common,
            icon: Clock,
            says: words.coming,
            amount: 75_000,
          })
        }}
      >
        {words.showComing}
      </Button>
      <Toaster />
    </div>
  )
}
