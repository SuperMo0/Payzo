import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Fragment, type ReactNode } from "react"
import { useTranslation } from "react-i18next"
import type { IntentAccount } from "@/shared/api/generated/model"
import "@/shared/i18n/customer-words"
import "./outcome.css"
import "./outcome-words"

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

/** Which of my accounts. With the digits too, because somebody can have two at one bank. */
export function MyAccount({
  account: { bank, ending },
}: {
  account: IntentAccount
}) {
  const { t } = useTranslation()
  const look = useLook()
  return (
    <>
      {t("outcome.yours")}
      <bdi className="block font-medium">{bank}</bdi>
      <span className="block font-medium">
        {t("home.accounts.short", { digits: inDigits(ending, look) })}
      </span>
    </>
  )
}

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
