import { cn } from "cn"
import type { ReactNode } from "react"
import { figureSize } from "./amount.tsx"
import { Keypad } from "./keypad.tsx"
import {
  formatAmount,
  nextTyped,
  typedAmount,
  typedText,
} from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

type AmountEntryProps = {
  label: string
  /** What was typed so far, such as "1250.5". Send `typedAmount(typed)` to the API. */
  typed: string
  onTypedChange: (typed: string) => void
  hint?: ReactNode
  error?: string
}

/** A large amount and the keys to type it. Fills the height it is given. */
export function AmountEntry({
  typed,
  onTypedChange,
  ...keypad
}: AmountEntryProps) {
  const look = useLook()
  const number = typedText(typed, look)
  return (
    <Keypad
      decimalPoint
      onKey={(key) => {
        onTypedChange(nextTyped(typed, key))
      }}
      {...keypad}
    >
      <span className="text-muted">{keypad.label}</span>
      {/* An output is read aloud whenever it changes. */}
      <output
        className={cn(
          "flex min-h-13 flex-wrap items-baseline justify-center gap-x-2",
          figureSize(number),
          !typed && "text-muted",
        )}
      >
        <bdi dir="ltr">{number}</bdi>
        <span className="font-sans text-base font-normal">
          {formatAmount(typedAmount(typed), look).unit}
        </span>
      </output>
    </Keypad>
  )
}
