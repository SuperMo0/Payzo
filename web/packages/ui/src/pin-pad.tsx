import { cn } from "cn"
import { type ReactNode, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import { Keypad } from "./keypad.tsx"
import { inDigits } from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

const LENGTH = 6

type PinPadProps = {
  label: string
  hint?: ReactNode
  /**
   * Gets the PIN as soon as it is complete, and answers with what to say if it isn't accepted. The
   * pad waits for the answer, then starts again from nothing.
   */
  onComplete: (pin: string) => Promise<string | undefined>
}

/**
 * Takes a PIN. The digits stay in this component's memory until they are handed over: they are never
 * in the page, in an input or in what a screen reader is told, which is only how many there are.
 */
export function PinPad({ label, hint, onComplete }: PinPadProps) {
  const { t } = useTranslation("ui")
  const look = useLook()
  const digits = useRef("")
  const [entered, setEntered] = useState(0)
  const [checking, setChecking] = useState(false)
  const [error, setError] = useState<string>()

  const press = (key: string) => {
    setError(undefined)
    digits.current =
      key === "delete" ? digits.current.slice(0, -1) : digits.current + key
    setEntered(digits.current.length)
    if (digits.current.length === LENGTH) void complete()
  }

  const complete = async () => {
    const pin = digits.current
    digits.current = ""
    setChecking(true)
    try {
      setError(await onComplete(pin))
    } finally {
      setChecking(false)
      setEntered(0)
    }
  }

  return (
    <Keypad
      label={label}
      hint={hint}
      error={error}
      busy={checking}
      onKey={press}
    >
      <h2 className="text-lg">{label}</h2>
      <span role="status" className="sr-only">
        {checking
          ? t("pin.checking")
          : entered
            ? t("pin.entered", {
                entered: inDigits(String(entered), look),
                length: inDigits(String(LENGTH), look),
              })
            : null}
      </span>
      <div
        aria-hidden
        className={cn(
          "my-6 flex gap-4",
          error && "motion-safe:animate-refuse",
          checking && "motion-safe:animate-pulse",
        )}
      >
        {Array.from({ length: LENGTH }, (_, place) => (
          <span
            key={place}
            className={cn(
              "size-4 rounded-full transition-[scale]",
              place < entered
                ? "border-8 border-ink"
                : "scale-75 border-2 border-line-strong",
            )}
          />
        ))}
      </div>
    </Keypad>
  )
}
