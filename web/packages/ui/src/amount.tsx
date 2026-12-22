import { cn } from "cn"
import { useTranslation } from "react-i18next"
import { type Flow, formatAmount, formatPhone, inDigits } from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

type AmountProps = {
  /** A whole number of hundredths of a lira, as the API sends it. */
  amount: number
  flow?: Flow
  /** The one large number on a screen. It takes a line of its own, and always fits on it. */
  large?: boolean
}

/** An amount of lira, in the person's language and digits. */
export function Amount({ amount, flow, large = false }: AmountProps) {
  const { number, unit } = formatAmount(amount, useLook(), flow)
  if (large)
    return (
      <span data-slot="amount" className="@container block w-full">
        <LargeAmount number={number} unit={unit} />
      </span>
    )
  return (
    <span data-slot="amount" className="whitespace-nowrap">
      <bdi dir="ltr">{number}</bdi> {unit}
    </span>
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
  <>
    {/* The space after the number is outside `bdi`, where the end of a line is the page's. */}
    <span className="me-1">
      <bdi
        dir="ltr"
        className={cn(
          "font-heading font-semibold whitespace-nowrap",
          number.length > 14
            ? "text-figure-longest"
            : number.length > 9
              ? "text-figure-long"
              : "text-figure",
        )}
      >
        {number}
      </bdi>
    </span>{" "}
    {unit}
  </>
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
