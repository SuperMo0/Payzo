import { Amount } from "@payzo/ui/amount"
import { Button } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { PinPad } from "@payzo/ui/pin-pad"
import { LockOpen, ScanFace } from "lucide-react"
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
    <div className="flex min-h-dvh flex-col p-3">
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

/** A new PIN is typed twice. Every pad after the first takes the focus over from the one before it. */
export const ChosenTwice = () => {
  const words = useWords({
    ar: {
      choose: "اختر رقماً سرياً",
      repeat: "أعد كتابة الرقم السري",
      different: "الرقمان مختلفان.",
      done: "تم",
    },
    en: {
      choose: "Choose a PIN",
      repeat: "Type your PIN again",
      different: "The two are different.",
      done: "Done",
    },
  })
  const [first, setFirst] = useState<string>()
  const [error, setError] = useState<string>()
  const [done, setDone] = useState(false)
  if (done) return <EmptyState icon={LockOpen} title={words.done} />
  return (
    <div className="flex min-h-dvh flex-col p-3">
      <PinPad
        key={first ? "repeat" : "choose"}
        autoFocus
        heading="h1"
        label={first ? words.repeat : words.choose}
        initialError={first ? undefined : error}
        onError={recordAsUnreachable}
        onComplete={(pin) => {
          if (first === undefined) setFirst(pin)
          else if (pin === first) setDone(true)
          else {
            setError(words.different)
            setFirst(undefined)
          }
          return Promise.resolve(undefined)
        }}
      />
    </div>
  )
}

/** No PIN can be checked, because no answer comes. */
export const Offline = () => {
  const words = useExample()
  return (
    <div className="flex min-h-dvh flex-col p-3">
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

/**
 * What the PIN approves stands on the same panel. After the right PIN, 246801, it stays there while something else answers, and
 * the six places hop. The key in the corner is for whoever would rather use Face ID.
 */
export const ForAPayment = () => {
  const words = useWords({
    ar: {
      to: "إلى سارة حداد",
      from: "من حسابك في بنك الياسمين",
      label: "اكتب رقمك السري",
      wrong: "الرقم السري غير صحيح. بقيت لك 4 محاولات.",
      asking: "نسأل البنك…",
      face: "ادفع ببصمة الوجه",
    },
    en: {
      to: "To Sara Haddad",
      from: "From your account at Jasmine Bank",
      label: "Type your PIN",
      wrong: "That PIN isn’t right. You have 4 tries left.",
      asking: "Asking the bank…",
      face: "Pay with Face ID",
    },
  })
  const [accepted, setAccepted] = useState(false)
  return (
    <div className="flex min-h-dvh flex-col p-3">
      <PinPad
        autoFocus
        label={words.label}
        isAccepted={accepted}
        waitingFor={words.asking}
        extraKey={{
          icon: ScanFace,
          label: words.face,
          onPress: () => {
            console.info("The phone is asked")
          },
        }}
        summary={
          <div className="flex w-full grow flex-col items-center justify-evenly pb-4">
            <h1 className="text-2xl">{words.to}</h1>
            <Amount amount={2_500_00} large />
            <p className="text-sm text-muted">{words.from}</p>
          </div>
        }
        onError={recordAsUnreachable}
        onComplete={async (pin) => {
          await wait()
          if (pin !== "246801") return words.wrong
          setAccepted(true)
        }}
      />
    </div>
  )
}

/** The PIN is the second way. What stands above it isn't orange, because the digits are. */
export const BesideFaceId = () => {
  const words = useWords({
    ar: { title: "بايزو مقفل", unlock: "فتح القفل", pin: "أو اكتب رقمك السري" },
    en: { title: "Payzo is locked", unlock: "Unlock", pin: "Or type your PIN" },
  })
  return (
    <div className="flex min-h-dvh flex-col p-3">
      <PinPad
        label={words.pin}
        onError={recordAsUnreachable}
        onComplete={() => Promise.resolve(undefined)}
      >
        <h1 className="px-2 pb-4 text-2xl">{words.title}</h1>
        <Button wide variant="strong" className="mt-auto">
          <ScanFace aria-hidden />
          {words.unlock}
        </Button>
      </PinPad>
    </div>
  )
}
