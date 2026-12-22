import { Button } from "@payzo/ui/button"
import { showToast, Toaster } from "@payzo/ui/toast"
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
