import { Fragment, type ReactNode } from "react"
import "./outcome.css"

/** What there is to know about a payment, one line each. */
export const Facts = ({ children }: { children: ReactNode }) => (
  <dl data-facts>{children}</dl>
)

/** Nothing at all if there is nothing to say, such as for a time that makes no sense (`useDates`). */
export const Fact = ({
  name,
  children,
}: {
  name: string
  children: ReactNode
}) =>
  children === "" ? null : (
    <div className="flex flex-wrap items-baseline justify-between gap-x-4 py-2 low:py-1">
      <dt className="text-sm">{name}</dt>
      <dd className="ms-auto min-w-0 text-end text-sm font-bold">{children}</dd>
    </div>
  )

/**
 * The bank knows the payment by it too. In groups, so that people can compare it, and in two halves where there is no room for
 * all of it. Its letters and digits stay as they are.
 */
export const PaymentNumber = ({ number }: { number: string }) => (
  <bdi dir="ltr" data-slot="payment-number">
    {(number.match(/.{1,16}/g) ?? []).map((half) => (
      <Fragment key={half}>
        <span className="inline-block">
          {half.replace(/.{4}(?=.)/g, "$& ")}
        </span>{" "}
      </Fragment>
    ))}
  </bdi>
)
