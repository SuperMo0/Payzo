import {
  type ComponentProps,
  type ReactNode,
  useEffect,
  useId,
  useRef,
  useState,
} from "react"
import { useTranslation } from "react-i18next"
import type { Problem } from "./error-state.tsx"
import { Keypad } from "./keypad.tsx"
import { cn } from "./lib/cn.ts"
import { inDigits } from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

const LENGTH = 6

type PinPadProps = {
  label: string
  hint?: ReactNode
  /**
   * Gets the PIN as soon as it is complete, and answers with what to say if it is refused. Then the
   * pad starts again from nothing. After an accepted PIN it stays full, and takes no more digits,
   * until the caller shows the next screen.
   */
  onComplete: (pin: string) => Promise<string | undefined>
  /** `onComplete` failed, so nobody knows whether the PIN is right. Records why, and names the problem. */
  onError: (error: unknown) => Problem
  /**
   * Why the person is here again, such as after two PINs that differ. Typing takes it away. A new one can also come while the pad is
   * there, if somebody else has sent the PIN.
   */
  initialError?: string
  /** Takes the keyboard's focus. Only for a screen that is there for nothing but this PIN. */
  autoFocus?: boolean
  /** The first heading of a screen is an `h1`. Below a screen's title, this is an `h2`. */
  heading?: "h1" | "h2"
  /**
   * What the PIN approves, such as a payment. It stands on the same panel, above the places. The label then moves below them,
   * and the summary has the heading.
   */
  summary?: ReactNode
  /** The PIN was right already, such as before a reload: the pad is full, and waits for the same as after the last digit. */
  isAccepted?: boolean
  /** What happens after the last digit, in place of "Checking…". It is read out when it changes. */
  waitingFor?: string
  /** The key in the corner, for another way than the PIN, such as Face ID. Without it, that place is empty. */
  extraKey?: ComponentProps<typeof Keypad>["extraKey"]
  /**
   * What stands above it, such as a title and the button for Face ID. Give the button `mt-auto`, so that it is
   * within reach of a thumb. The label then moves down to the places.
   */
  children?: ReactNode
}

/**
 * Takes a PIN. The digits stay in this component's memory until they are handed over: they are never
 * in the page, in an input or in what a screen reader is told, which is only how many there are.
 */
export function PinPad({
  label,
  hint,
  onComplete,
  onError,
  initialError,
  autoFocus = false,
  heading: Heading = "h2",
  summary,
  isAccepted = false,
  waitingFor,
  extraKey,
  children,
}: PinPadProps) {
  const { t } = useTranslation("ui")
  const look = useLook()
  const digits = useRef("")
  const [typed, setEntered] = useState(0)
  const entered = isAccepted ? LENGTH : typed
  const [error, setError] = useState(initialError)
  const [given, setGiven] = useState(initialError)
  if (given !== initialError) {
    setGiven(initialError)
    setError(initialError)
  }
  const pad = useRef<HTMLDivElement>(null)
  const complete = entered === LENGTH
  /** Nobody should approve what they haven't heard, so it is said together with the label. */
  const summaryId = useId()
  const waiting = waitingFor ?? t("pin.checking")

  useEffect(() => {
    if (autoFocus) pad.current?.focus()
  }, [autoFocus])

  const press = (key: string) => {
    setError(undefined)
    digits.current =
      key === "delete" ? digits.current.slice(0, -1) : digits.current + key
    setEntered(digits.current.length)
    if (digits.current.length === LENGTH) void check()
  }

  const check = async () => {
    const pin = digits.current
    digits.current = ""
    let refusal: string | undefined
    try {
      refusal = await onComplete(pin)
    } catch (error) {
      const problem = onError(error)
      refusal = `${t(`error.${problem}.title`)}. ${t(`error.${problem}.whatToDo`)}`
    }
    if (refusal === undefined) return
    setError(refusal)
    setEntered(0)
  }

  return (
    <Keypad
      ref={pad}
      autoFocus={autoFocus}
      label={label}
      describedBy={summary ? summaryId : undefined}
      hint={summary ? (complete ? waiting : (hint ?? label)) : hint}
      error={error}
      busy={complete}
      onKey={press}
      extraKey={complete ? extraKey : undefined}
      above={
        summary
          ? undefined
          : (children ?? (
              <Heading className="px-2 pb-4 text-2xl">{label}</Heading>
            ))
      }
    >
      {summary ? (
        <div id={summaryId} className="contents">
          {summary}
        </div>
      ) : null}
      {children ? <Heading className="mb-3 text-lg">{label}</Heading> : null}
      <span role="status" className="sr-only">
        {complete
          ? waiting
          : entered
            ? t("pin.entered", {
                entered: inDigits(String(entered), look),
                length: inDigits(String(LENGTH), look),
              })
            : null}
      </span>
      <div
        aria-hidden
        data-part="pin"
        className={cn(
          "flex w-full max-w-76 gap-2",
          error && "motion-safe:animate-refuse",
        )}
      >
        {Array.from({ length: LENGTH }, (_, place) => (
          <span
            key={place}
            // The ring stays around the ball, whose orange is faint on a light screen.
            className="aspect-square flex-1 rounded-full border-2 border-line-strong bg-control"
          >
            <span
              className={cn(
                "block size-full ball transition-[scale]",
                place < entered ? "scale-100" : "scale-0",
                complete
                  ? "stagger motion-safe:animate-hop"
                  : place < entered && "motion-safe:animate-drop",
              )}
            />
          </span>
        ))}
      </div>
    </Keypad>
  )
}
