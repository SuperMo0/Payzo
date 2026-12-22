import { cn } from "cn"
import { type ReactNode, useId } from "react"
import { figureSize } from "./amount.tsx"
import { Keypad, keyTyped } from "./keypad.tsx"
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
  /** Something worth knowing while typing. An error takes its place. */
  hint?: ReactNode
  error?: string
}

/** A large amount and the keys to type it. Fills the height it is given. */
export function AmountEntry({
  label,
  typed,
  onTypedChange,
  hint,
  error,
}: AmountEntryProps) {
  const id = useId()
  const look = useLook()
  const number = typedText(typed, look)

  const press = (key: string) => {
    onTypedChange(nextTyped(typed, key))
  }

  return (
    <div
      role="group"
      aria-labelledby={`${id}-label`}
      aria-describedby={`${id}-note`}
      className="flex grow flex-col"
      onKeyDown={(event) => {
        const key = keyTyped(event)
        if (key) press(key)
      }}
    >
      <div className="flex grow flex-col items-center justify-center py-4 text-center">
        <span id={`${id}-label`} className="text-muted">
          {label}
        </span>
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
        <div id={`${id}-note`} className="min-h-6 text-sm text-muted">
          {error ? (
            <span role="alert" className="text-danger">
              {error}
            </span>
          ) : (
            hint
          )}
        </div>
      </div>
      <Keypad decimalPoint onKey={press} />
    </div>
  )
}
