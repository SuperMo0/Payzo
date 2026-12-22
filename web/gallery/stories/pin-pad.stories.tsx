import { EmptyState } from "@payzo/ui/empty-state"
import { PinPad } from "@payzo/ui/pin-pad"
import { LockOpen } from "lucide-react"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "PIN pad" }

const useExample = () =>
  useWords({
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

const wait = () => new Promise((done) => setTimeout(done, 800))

/** An app sends it to telemetry with `recordError`. */
const recordAsUnreachable = (error: unknown) => {
  console.error(error)
  return "unreachable" as const
}

/** Only 246801 is accepted, and the next screen takes a moment. */
export const Pin = () => {
  const [accepted, setAccepted] = useState(false)
  const words = useExample()
  return (
    <div className="flex min-h-dvh flex-col p-6">
      {accepted ? (
        <EmptyState icon={LockOpen} title={words.right} />
      ) : (
        <PinPad
          label={words.label}
          hint={words.hint}
          onError={recordAsUnreachable}
          onComplete={async (pin) => {
            console.info("The PIN was sent")
            await wait()
            if (pin !== "246801") return words.wrong
            void wait().then(() => {
              setAccepted(true)
            })
          }}
        />
      )}
    </div>
  )
}

/** No PIN can be checked, because no answer comes. */
export const Offline = () => {
  const words = useExample()
  return (
    <div className="flex min-h-dvh flex-col p-6">
      <PinPad
        label={words.label}
        hint={words.hint}
        onError={recordAsUnreachable}
        onComplete={async () => {
          await wait()
          throw new Error("No answer")
        }}
      />
    </div>
  )
}
