import { cn } from "cn"
import { Delete } from "lucide-react"
import type { KeyboardEvent, ReactNode } from "react"
import { useTranslation } from "react-i18next"
import { inDigits } from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

type KeypadProps = {
  /** Gets "0" to "9", "." or "delete". */
  onKey: (key: string) => void
  /** Whether it has a key for the decimal point. */
  decimalPoint?: boolean
  /** Ignores taps for a moment, without losing the focus. */
  busy?: boolean
}

/**
 * Large number keys at the bottom of the screen, within reach of a thumb. Used by `AmountEntry` and
 * `PinPad`, which also take the keys of a real keyboard: see `keyTyped`. In Arabic, too, the keys of
 * a phone go from left to right.
 */
export function Keypad({
  onKey,
  decimalPoint = false,
  busy = false,
}: KeypadProps) {
  const { t } = useTranslation("ui")
  const look = useLook()

  const key = (value: string, children: ReactNode, label?: string) => (
    <button
      key={value}
      type="button"
      aria-label={label}
      aria-disabled={busy}
      className={cn(
        "flex min-h-14 items-center justify-center rounded-md font-heading text-xl font-semibold -outline-offset-2 transition-colors select-none active:bg-surface-strong active:duration-0",
        busy && "opacity-60",
      )}
      onClick={() => {
        if (!busy) onKey(value)
      }}
    >
      {children}
    </button>
  )

  return (
    <div dir="ltr" className="grid grid-cols-3 gap-1">
      {Array.from("123456789", (digit) => key(digit, inDigits(digit, look)))}
      {decimalPoint ? (
        key(".", look.digits === "arabic" ? "٫" : ".", t("keypad.decimalPoint"))
      ) : (
        <span />
      )}
      {key("0", inDigits("0", look))}
      {key("delete", <Delete aria-hidden />, t("keypad.delete"))}
    </div>
  )
}

/** The same key when it is typed on a real keyboard, in either kind of digits. */
export function keyTyped({ key, ctrlKey, metaKey, altKey }: KeyboardEvent) {
  if (ctrlKey || metaKey || altKey) return undefined
  if (key === "Backspace") return "delete"
  if (/^[.,٫]$/.test(key)) return "."
  if (/^[٠-٩]$/.test(key)) return String("٠١٢٣٤٥٦٧٨٩".indexOf(key))
  return /^\d$/.test(key) ? key : undefined
}
