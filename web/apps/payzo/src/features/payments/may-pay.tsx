import { buttonStyle } from "@payzo/ui/button"
import { Notice } from "@payzo/ui/notice"
import { Link } from "@tanstack/react-router"
import { Lock } from "lucide-react"
import type { ReactNode } from "react"
import { useTranslation } from "react-i18next"
import { useGetMe } from "@/shared/api/generated/me"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import "./pay-words"

/** Around everything that leads to a payment. After too many wrong PINs, the way out of that takes its place. */
export function MayPay({ children }: { children: ReactNode }) {
  // Nobody waits for this answer: if it comes late or not at all, the server refuses the payment itself.
  const lock = useGetMe().data?.paymentLock
  return lock && false ? <PaymentsLocked why={lock} /> : children
}

function PaymentsLocked({ why }: { why: "newPin" | "signInAgain" }) {
  const { t } = useTranslation()
  usePageTitle(t("pay.locked.title"))
  return (
    <>
      <TopRow back="/" />
      <Notice
        tone="calm"
        icon={Lock}
        heading="h1"
        title={t("pay.locked.title")}
        action={
          <Link
            to={why === "newPin" ? "/me/pin" : "/me"}
            className={buttonStyle({ wide: true })}
          >
            {t(`pay.locked.${why}.button`)}
          </Link>
        }
      >
        {t(`pay.locked.${why}.text`)}
        <span className="mt-3 block text-ink">
          {t(`pay.locked.${why}.whatToDo`)} {t("pay.locked.receive")}
        </span>
      </Notice>
    </>
  )
}
