import { Button } from "@payzo/ui/button"
import { ConfirmDialog } from "@payzo/ui/confirm-dialog"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Dialog" }

function Example({ destructive = false }) {
  const [open, setOpen] = useState(true)
  const words = useWords({
    ar: {
      button: "افتح السؤال",
      title: destructive
        ? "تسجيل الخروج من هذا الهاتف؟"
        : "إرسال الطلب إلى سارة؟",
      text: destructive
        ? "ستحتاج إلى رمز جديد لتدخل من هذا الهاتف مرة أخرى."
        : "ستراه خلال ثوانٍ، ولها أن تقبله أو ترفضه.",
      confirm: destructive ? "تسجيل الخروج" : "أرسل الطلب",
    },
    en: {
      button: "Open the question",
      title: destructive
        ? "Sign out of this phone?"
        : "Send the request to Sara?",
      text: destructive
        ? "You’ll need a new code to sign in on this phone again."
        : "She’ll see it in a few seconds, and can accept or refuse it.",
      confirm: destructive ? "Sign out" : "Send request",
    },
  })
  return (
    <div className="p-6">
      <ConfirmDialog
        open={open}
        onOpenChange={setOpen}
        trigger={<Button wide>{words.button}</Button>}
        title={words.title}
        confirm={words.confirm}
        destructive={destructive}
        onConfirm={() => undefined}
      >
        {words.text}
      </ConfirmDialog>
    </div>
  )
}

export const Question = () => <Example />
export const Destructive = () => <Example destructive />
