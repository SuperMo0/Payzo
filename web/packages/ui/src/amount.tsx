import { cn } from "cn"
import { type Flow, formatAmount, formatPhone } from "./lib/format.ts"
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

/** A phone number in its international form, such as +963944123456. */
export function PhoneNumber({ phone }: { phone: string }) {
  return formatPhone(phone, useLook())
}
