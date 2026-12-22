import { cn } from "cn"
import { type Direction, formatAmount, formatPhone } from "./lib/format.ts"
import { useLook } from "./lib/look.ts"

type AmountProps = {
  /** A whole number of hundredths of a lira, as the API sends it. */
  amount: number
  direction?: Direction
  /** The one large number on a screen. */
  large?: boolean
}

/** An amount of lira, in the person's language and digits. */
export function Amount({ amount, direction, large = false }: AmountProps) {
  const { number, unit } = formatAmount(amount, useLook(), direction)
  return (
    <span
      data-slot="amount"
      className={large ? figureSize(number) : "whitespace-nowrap"}
    >
      <bdi dir="ltr" className="whitespace-nowrap">
        {number}
      </bdi>
      <span className={cn(large && "ms-1 font-sans text-base font-normal")}>
        {" "}
        {unit}
      </span>
    </span>
  )
}

/** As large as fits on a small phone in one line. */
export const figureSize = (number: string) =>
  cn(
    "font-heading font-semibold",
    number.length > 14
      ? "text-xl"
      : number.length > 9
        ? "text-2xl"
        : "text-3xl",
  )

/** A phone number in its international form, such as +963944123456. */
export function PhoneNumber({ phone }: { phone: string }) {
  return formatPhone(phone, useLook())
}
