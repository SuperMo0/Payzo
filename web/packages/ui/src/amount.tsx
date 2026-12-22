import { useTranslation } from "react-i18next"
import { cn } from "./lib/cn.ts"
import {
  currencySign,
  type Flow,
  formatAmount,
  formatPhone,
  inDigits,
} from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

type AmountProps = {
  /** A whole number of hundredths of a lira, as the API sends it. */
  amount: number
  flow?: Flow
  /** The one large number on a screen. It takes a line of its own, and always fits on it. */
  large?: boolean
}

/** An amount of lira, in the person's language and digits, with the sign of the currency beside it. */
export function Amount({ amount, flow, large = false }: AmountProps) {
  const { number, unit } = formatAmount(amount, useLook(), flow)
  if (large)
    return (
      <span data-slot="amount" className="@container block w-full">
        <LargeAmount number={number} unit={unit} />
      </span>
    )
  return (
    // The sign says which way this reads, also between words in the other language.
    <span data-slot="amount" dir="auto" className="whitespace-nowrap">
      <bdi dir="ltr">{number}</bdi> <Sign word={unit} />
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

/** Goes in a `@container`, whose width decides how large the number can be. */
export const LargeAmount = ({
  number,
  unit,
}: {
  number: string
  unit: string
}) => (
  <span
    className={cn(sizeOf(number.length), "leading-figure whitespace-nowrap")}
  >
    {/* The space after the number is outside `bdi`, where the end of a line is the page's. */}
    <span className="me-1">
      <bdi dir="ltr" className="font-bold tracking-figure">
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
