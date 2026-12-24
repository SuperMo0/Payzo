import { AmountEntry } from "@payzo/ui/amount-entry"
import { Button } from "@payzo/ui/button"
import { amountText, typedFrom } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { typedAmount } from "@payzo/ui/lib/typed-amount"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Amount keypad" }

const BALANCE = 1_248_050

const useExample = () => {
  const look = useLook()
  return useWords({
    ar: {
      label: "كم تريد أن ترسل؟",
      hint: `رصيدك في البنك ${amountText(BALANCE, look)}`,
      error: "هذا أكثر من رصيدك في البنك.",
      next: "متابعة",
    },
    en: {
      label: "How much do you want to send?",
      hint: `Your bank balance is ${amountText(BALANCE, look)}`,
      error: "That’s more than your bank balance.",
      next: "Continue",
    },
  })
}

function Example({ start = "" }: { start?: string }) {
  const [typed, setTyped] = useState(start)
  const words = useExample()
  const amount = typedAmount(typed)
  const tooMuch = amount > BALANCE
  return (
    <div className="flex min-h-dvh flex-col gap-2 p-3">
      <AmountEntry
        label={words.label}
        typed={typed}
        onTypedChange={setTyped}
        hint={words.hint}
        error={tooMuch ? words.error : undefined}
      />
      <Button wide disabled={!amount || tooMuch}>
        {words.next}
      </Button>
    </div>
  )
}

/** Whom it is for stands above, and where it comes from below, on the same panel. */
export const ToSomebody = () => {
  const [typed, setTyped] = useState("")
  const words = useWords({
    ar: {
      label: "المبلغ",
      to: "إلى سارة حداد",
      note: "أضف ملاحظة",
      from: "من حسابك في بنك الياسمين",
    },
    en: {
      label: "Amount",
      to: "To Sara Haddad",
      note: "Add a note",
      from: "From your account at Jasmine Bank",
    },
  })
  return (
    <div className="flex min-h-dvh flex-col p-3">
      <AmountEntry
        autoFocus
        label={words.label}
        typed={typed}
        onTypedChange={setTyped}
        above={<h1 className="text-2xl">{words.to}</h1>}
      >
        <button type="button" className="mt-auto min-h-11 px-4 text-muted">
          {words.note}
        </button>
        <p className="mt-2 self-stretch rounded-field stands-out px-3 py-4 text-start text-sm">
          {words.from}
        </p>
      </AmountEntry>
    </div>
  )
}

export const Empty = () => <Example />
export const Filled = () => <Example start={typedFrom(125_050)} />
export const TooMuch = () => <Example start="250000000" />
