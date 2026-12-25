import { Delete, type LucideIcon } from "lucide-react"
import { type KeyboardEvent, type ReactNode, type Ref, useId } from "react"
import { useTranslation } from "react-i18next"
import { cn } from "./lib/cn.ts"
import { inDigits, toWesternDigits } from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

type KeypadProps = {
  /** What is being typed, for a screen reader. */
  label: string
  /** The id of what a screen reader says besides, such as whom an amount is for. The hint or the error comes after it. */
  describedBy?: string
  /** What stands above the panel, on the ground, and isn't part of it. Without it, the panel takes all the room. */
  above?: ReactNode
  /** Shows what was typed so far. */
  children: ReactNode
  /** Something worth knowing while typing. An error takes its place. */
  hint?: ReactNode
  error?: string
  /** What comes last on the panel, such as the account that an amount is paid from. */
  below?: ReactNode
  /** Gets "0" to "9", "." or "delete", from a tap or from a real keyboard. */
  onKey: (key: string) => void
  /** Whether it has a key for the decimal point. */
  decimalPoint?: boolean
  /** What the key in the corner does if it isn't the decimal point. */
  extraKey?: { icon: LucideIcon; label: string; onPress: () => void }
  /** Ignores every key for a moment, without losing the focus. */
  busy?: boolean
  /** Whether a new screen gives it the focus, so that a real keyboard works at once. */
  autoFocus?: boolean
  ref?: Ref<HTMLDivElement>
}

/**
 * What is being typed, on a panel above large number keys within reach of a thumb. Fills the height it is given.
 * `AmountEntry` and `PinPad` are made with it. In Arabic, too, the keys go from left to right.
 */
export function Keypad({
  label,
  describedBy,
  above,
  children,
  hint,
  error,
  below,
  onKey,
  decimalPoint = false,
  extraKey,
  busy = false,
  autoFocus = false,
  ref,
}: KeypadProps) {
  const { t } = useTranslation("ui")
  const look = useLook()
  const noteId = useId()

  const press = (key: string) => {
    if (!busy && (decimalPoint || key !== ".")) onKey(key)
  }

  const key = (value: string, children: ReactNode, label?: string) => (
    <button
      key={value}
      type="button"
      aria-label={label}
      aria-disabled={busy}
      className={cn(KEY, busy && "opacity-60")}
      onKeyDown={value === "delete" ? undefined : ignoreHeldEnter}
      onClick={() => {
        press(value)
      }}
    >
      {children}
    </button>
  )

  return (
    <div
      className="flex grow flex-col gap-2"
      onKeyDown={(event) => {
        const key = keyTyped(event)
        // A key that is held down counts once, or it would try one PIN after another.
        if (key && (!event.repeat || key === "delete")) press(key)
      }}
    >
      {above ? <div className="flex grow flex-col">{above}</div> : null}
      <div
        ref={ref}
        role="group"
        tabIndex={-1}
        data-autofocus={autoFocus || undefined}
        aria-label={label}
        aria-describedby={cn(describedBy, noteId)}
        className={cn("flex flex-col gap-2 outline-none", !above && "grow")}
      >
        <div
          data-slot="panel"
          className={cn(
            "flex flex-col items-center justify-center rounded-panel panel p-5 text-center lowest:p-3",
            !above && "grow",
          )}
        >
          {children}
          {/* An email address in it is one long word, which breaks only if this can't grow. */}
          <div id={noteId} className="mt-3 max-w-full text-muted empty:hidden">
            {error ? (
              <span role="alert" className="font-bold text-danger">
                {error}
              </span>
            ) : (
              hint
            )}
          </div>
          {below}
        </div>
        <div dir="ltr" className="grid grid-cols-3 gap-2">
          {Array.from("123456789", (digit) =>
            key(digit, inDigits(digit, look)),
          )}
          {decimalPoint ? (
            key(
              ".",
              look.digits === "arabic" ? "٫" : ".",
              t("keypad.decimalPoint"),
            )
          ) : extraKey ? (
            <ExtraKey {...extraKey} busy={busy} />
          ) : (
            <span />
          )}
          {key("0", inDigits("0", look))}
          {key(
            "delete",
            <Delete aria-hidden className="size-[1em]" />,
            t("keypad.delete"),
          )}
        </div>
      </div>
    </div>
  )
}

const KEY = cn(
  "flex min-h-key items-center justify-center rounded-button border border-transparent bg-surface text-xl font-bold transition-[scale,background-color] select-none active:scale-96 active:bg-surface-strong active:duration-0",
)

const ExtraKey = ({
  icon: Icon,
  label,
  onPress,
  busy,
}: NonNullable<KeypadProps["extraKey"]> & { busy: boolean }) => (
  <button
    type="button"
    aria-label={label}
    aria-disabled={busy}
    className={cn(KEY, busy && "opacity-60")}
    onClick={() => {
      if (!busy) onPress()
    }}
  >
    <Icon aria-hidden className="size-[1em]" />
  </button>
)

/** Enter, held down on one of our keys, would tap it again and again. */
function ignoreHeldEnter(event: KeyboardEvent) {
  if (event.repeat && event.key === "Enter") event.preventDefault()
}

/**
 * The same key on a real keyboard, in either kind of digits. A comma only groups them, as in 1,250.50
 * or ١٬٢٥٠٫٥٠, so it does nothing here.
 */
function keyTyped({ key, ctrlKey, metaKey, altKey }: KeyboardEvent) {
  if (ctrlKey || metaKey || altKey) return undefined
  if (key === "Backspace") return "delete"
  if (key === "." || key === "٫") return "."
  const digit = toWesternDigits(key)
  return /^\d$/.test(digit) ? digit : undefined
}
