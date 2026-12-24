import { type ReactNode, useId } from "react"
import { LargeAmount } from "./amount.tsx"
import { Keypad } from "./keypad.tsx"
import { cn } from "./lib/cn.ts"
import { formatAmount, typedText } from "./lib/format.ts"
import { useLook } from "./lib/look.ts"
import { nextTyped, typedAmount } from "./lib/typed-amount.ts"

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
  /** What stands above the amount in place of the label, such as whom it is for. */
  above?: ReactNode
  /** What stands below it on the same panel, such as the account that it comes from. */
  children?: ReactNode
  /** Whether a new screen gives the keys the focus, so that a real keyboard works at once. */
  autoFocus?: boolean
}

/** A large amount and the keys to type it. Fills the height it is given. */
export function AmountEntry({
  typed,
  onTypedChange,
  above,
  children,
  ...keypad
}: AmountEntryProps) {
  const look = useLook()
  const aboveId = useId()
  return (
    <Keypad
      decimalPoint
      describedBy={above ? aboveId : undefined}
      onKey={(key) => {
        onTypedChange(nextTyped(typed, key))
      }}
      below={children}
      {...keypad}
    >
      {above ? (
        <div id={aboveId} className="contents">
          {above}
        </div>
      ) : (
        <span className="text-muted">{keypad.label}</span>
      )}
      {/* An output is read aloud whenever it changes. */}
      <output
        className={cn(
          "@container flex min-h-26 w-full items-center justify-center low:min-h-20 lowest:min-h-14",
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
