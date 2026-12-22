import { AmountEntry } from "@payzo/ui/amount-entry"
import { Button } from "@payzo/ui/button"
import { amountText, typedAmount } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Amount keypad" }

const useExample = () => {
  const look = useLook()
  return useWords({
    ar: {
      label: "كم تريد أن ترسل؟",
      hint: `رصيدك في البنك ${amountText(1_248_050, look)}`,
      error: "هذا أكثر من رصيدك في البنك.",
      next: "متابعة",
    },
    en: {
      label: "How much do you want to send?",
      hint: `Your bank balance is ${amountText(1_248_050, look)}`,
      error: "That’s more than your bank balance.",
      next: "Continue",
    },
  })
}

function Example({ start = "" }: { start?: string }) {
  const [typed, setTyped] = useState(start)
  const words = useExample()
  return (
    <div className="flex min-h-dvh flex-col gap-4 p-6">
      <AmountEntry
        label={words.label}
        typed={typed}
        onTypedChange={setTyped}
        hint={words.hint}
        error={typedAmount(typed) > 1_248_050 ? words.error : undefined}
      />
      <Button wide disabled={!typedAmount(typed)}>
        {words.next}
      </Button>
    </div>
  )
}

export const Empty = () => <Example />
export const Filled = () => <Example start="1250.5" />
export const TooMuch = () => <Example start="250000000" />
