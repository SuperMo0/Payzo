import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Link, type LinkProps } from "@tanstack/react-router"
import { Landmark } from "lucide-react"
import { useTranslation } from "react-i18next"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import type { Refusal } from "./finish-link"
import "./words"

/** Where to go next. */
const NEXT: Record<Refusal, LinkProps["to"]> = {
  elsewhere: "/sign-in",
  "link-cancelled": "/link",
  "link-over": "/link",
  "link-refused": "/link",
  "other-phone": "/link",
  "too-young": "/",
  "already-on-payzo": "/me",
  "another-person": "/link",
  "bank-silent": "/link",
}

/** The account isn't linked. Says why, and what the person can do now. */
export function LinkRefused({ why }: { why: Refusal }) {
  const { t } = useTranslation()
  const look = useLook()
  const age = inDigits("18", look)
  const title = t(`link.refused.${why}.title`, { age })
  usePageTitle(title)
  return (
    <>
      <TopRow />
      <EmptyState
        heading="h1"
        icon={Landmark}
        title={title}
        action={
          <Link to={NEXT[why]} replace className={buttonStyle({ wide: true })}>
            {t(`link.refused.${why}.next`)}
          </Link>
        }
      >
        {t(`link.refused.${why}.text`, { age })}
      </EmptyState>
    </>
  )
}
