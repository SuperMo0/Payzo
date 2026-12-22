import type { Ref } from "react"
import { Field } from "./field.tsx"
import { inDigits, toWesternDigits } from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

const LENGTH = 6

type CodeFieldProps = {
  label: string
  hint?: string
  error?: string
  /** What was typed so far, in western digits. */
  value: string
  onValueChange: (code: string) => void
  /** Gets the code as soon as its last digit is there, so nobody has to look for a button. */
  onComplete: (code: string) => void
  readOnly?: boolean
  /** The id of a text above it that a screen reader reads with it. */
  "aria-describedby"?: string
  /** Whether a new screen gives it the focus. */
  autoFocus?: boolean
  ref?: Ref<HTMLInputElement>
}

/**
 * Takes the six digits that Payzo sent to a phone. It is one field, because the phone can then fill
 * the code in and people can paste it, also with the words around it.
 */
export function CodeField({
  value,
  onValueChange,
  onComplete,
  autoFocus = false,
  ...props
}: CodeFieldProps) {
  const look = useLook()
  return (
    <Field
      {...props}
      data-autofocus={autoFocus || undefined}
      type="text"
      name="code"
      inputMode="numeric"
      autoComplete="one-time-code"
      autoCorrect="off"
      spellCheck={false}
      enterKeyHint="done"
      required
      leftToRight
      className="text-center font-heading text-xl font-semibold tracking-code rtl:text-center"
      value={inDigits(value, look)}
      onChange={(event) => {
        const typed = toWesternDigits(event.currentTarget.value)
        const code = typed.replace(/\D/g, "").slice(0, LENGTH)
        if (code === value) return
        onValueChange(code)
        if (code.length === LENGTH) onComplete(code)
      }}
    />
  )
}
