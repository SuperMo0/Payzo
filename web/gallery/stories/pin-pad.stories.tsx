import { EmptyState } from "@payzo/ui/empty-state"
import { PinPad } from "@payzo/ui/pin-pad"
import { LockOpen } from "lucide-react"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "PIN pad" }

/** Only 246801 is accepted. */
export const Pin = () => {
  const [accepted, setAccepted] = useState(false)
  const words = useWords({
    ar: {
      label: "أدخل رقمك السري",
      hint: "ستة أرقام اخترتها عند التسجيل",
      wrong: "الرقم السري غير صحيح. حاول مرة أخرى.",
      right: "الرقم السري صحيح",
    },
    en: {
      label: "Enter your PIN",
      hint: "The six digits you chose when you signed up",
      wrong: "That PIN isn’t right. Try again.",
      right: "That’s the right PIN",
    },
  })
  return (
    <div className="flex min-h-dvh flex-col p-6">
      {accepted ? (
        <EmptyState icon={LockOpen} title={words.right} />
      ) : (
        <PinPad
          label={words.label}
          hint={words.hint}
          onComplete={async (pin) => {
            await new Promise((done) => setTimeout(done, 800))
            if (pin !== "246801") return words.wrong
            setAccepted(true)
          }}
        />
      )}
    </div>
  )
}
