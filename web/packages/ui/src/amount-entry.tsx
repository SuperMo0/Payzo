import type { ReactNode } from "react"
import { LargeAmount } from "./amount.tsx"
import { Keypad } from "./keypad.tsx"
import { cn } from "./lib/cn.ts"
import {
  formatAmount,
  nextTyped,
  typedAmount,
  typedText,
} from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

type AmountEntryProps = {
  label: string
  /**
   * What was typed so far, such as "1250.5". Send `typedAmount(typed)` to the API, and start from
   * `typedFrom(amount)` when there is an amount already.
   */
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
          "@container flex min-h-26 w-full items-center justify-center",
          !typed && "text-muted",
        )}
      >
        <LargeAmount
          number={typedText(typed, look)}
          unit={formatAmount(typedAmount(typed), look).unit}
        />
      </output>
    </Keypad>
  )
}
