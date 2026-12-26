import {
  type Ref,
  useEffectEvent,
  useLayoutEffect,
  useRef,
  useState,
} from "react"
import { useTranslation } from "react-i18next"
import { cn } from "./lib/cn.ts"
import {
  currencySign,
  type Flow,
  formatAmount,
  formatPhone,
  inDigits,
} from "./lib/format.ts"
import { type Preferences, useLook } from "./lib/look.ts"
import { wantsLessMotion } from "./lib/motion.ts"

type AmountProps = {
  /** A whole number of hundredths of a lira, as the API sends it. */
  amount: number
  flow?: Flow
  /** The one large number on a screen. It takes a line of its own, and always fits on it. */
  large?: boolean
  /** A large one counts up to itself when it comes, and from there to a higher one. */
  counts?: boolean
  /** The sign is smaller than the number, as beside a large one. */
  smallSign?: boolean
  /** Where there is no room for both, the sign goes to a line of its own. Nothing ever breaks the number. */
  wraps?: boolean
}

/** An amount of lira, in the person's language and digits, with the sign of the currency beside it. */
export function Amount({
  amount,
  flow,
  large = false,
  counts = false,
  smallSign = false,
  wraps = false,
}: AmountProps) {
  const { number, unit } = formatAmount(amount, useLook(), flow)
  if (large)
    return (
      <span data-slot="amount" className="@container block w-full">
        {counts ? (
          <Counting amount={amount} number={number} unit={unit} />
        ) : (
          <LargeAmount number={number} unit={unit} />
        )}
      </span>
    )
  return (
    // The sign says which way this reads, also between words in the other language.
    <span
      data-slot="amount"
      dir="auto"
      className={cn(
        !wraps && "whitespace-nowrap",
        number.length > 12 && "text-long",
      )}
    >
      <bdi dir="ltr">{number}</bdi>{" "}
      <span className={smallSign ? "text-unit" : undefined}>
        <Sign word={unit} />
      </span>
    </span>
  )
}

/** The more characters, the smaller they are, so that an amount never needs a second line. */
const VARIANTS = [
  [5, "text-figure"],
  [6, "text-figure-6"],
  [7, "text-figure-7"],
  [9, "text-figure-9"],
  [14, "text-figure-14"],
] as const
const sizeOf = (characters: number) =>
  VARIANTS.find(([most]) => characters <= most)?.[1] ?? "text-figure-21"

/**
 * "ل.س" or "SYP". A screen reader hears the word instead, which is a style: so nobody who copies the amount
 * gets both.
 */
function Sign({ word }: { word: string }) {
  return (
    <>
      <span aria-hidden className="font-medium">
        {currencySign(useLook())}
      </span>
      <span
        data-word={word}
        className="sr-only before:content-[attr(data-word)]"
      />
    </>
  )
}

/** A large amount that counts up to itself when it comes, and when it gets higher. A lower one is just there. */
function Counting({
  amount,
  unit,
  number,
}: {
  amount: number
  unit: string
  number: string
}) {
  const digits = useRef<HTMLElement>(null)
  const look = useLook()
  const [count, setCount] = useState({ from: amount * 0.8, to: amount })
  if (count.to !== amount) setCount({ from: count.to, to: amount })
  const start = useEffectEvent(() =>
    countUp(digits.current!, count.from, amount, look),
  )
  useLayoutEffect(() => start(), [amount])
  return <LargeAmount ref={digits} number={number} unit={unit} />
}

const COUNTS_FOR_MS = 720

/**
 * Lets another number count up to the real one, in its place. The real one is only invisible
 * meanwhile: it keeps the room, and whoever listens or copies gets nothing else.
 */
function countUp(
  real: HTMLElement,
  from: number,
  amount: number,
  look: Preferences,
) {
  if (from >= amount || wantsLessMotion()) return undefined
  const counter = real.cloneNode() as HTMLElement
  counter.ariaHidden = "true"
  counter.classList.add("absolute", "start-0", "top-0")
  real.style.opacity = "0"
  real.after(counter)

  const start = performance.now()
  let frame = 0
  const stop = () => {
    cancelAnimationFrame(frame)
    counter.remove()
    real.style.opacity = ""
  }
  const count = (now: number) => {
    const left = 1 - Math.max(0, now - start) / COUNTS_FOR_MS
    if (left <= 0) {
      stop()
      return
    }
    // Whole lira, because a fraction would only flicker.
    const lira = Math.round((amount - (amount - from) * left ** 4) / 100)
    counter.textContent = formatAmount(lira * 100, look).number
    frame = requestAnimationFrame(count)
  }
  count(start)
  return stop
}

/** Goes in a `@container`, whose width decides how large the number can be. */
export const LargeAmount = ({
  number,
  unit,
  ref,
}: {
  number: string
  unit: string
  /** Where the digits are. */
  ref?: Ref<HTMLElement>
}) => (
  <span
    className={cn(sizeOf(number.length), "leading-figure whitespace-nowrap")}
  >
    {/* The space after the number is outside `bdi`, where the end of a line is the page's. */}
    <span className="relative me-1">
      <bdi ref={ref} dir="ltr" className="font-bold tracking-figure">
        {number}
      </bdi>
    </span>
    <span className="text-unit">
      {" "}
      <Sign word={unit} />
    </span>
  </span>
)

/** A phone number in its international form, such as +963944123456, or mostly hidden: +963••••••456. */
export function PhoneNumber({ phone }: { phone: string }) {
  const { t } = useTranslation("ui")
  const look = useLook()
  if (!phone.includes("•")) return formatPhone(phone, look)
  // Nobody wants to hear six dots.
  const ending = inDigits(phone.slice(-3), look)
  return (
    <span role="img" aria-label={t("phoneEnding", { digits: ending })}>
      {formatPhone(phone, look)}
    </span>
  )
}
