import { iconButtonStyle } from "@payzo/ui/button"
import { Link, type LinkProps } from "@tanstack/react-router"
import { ArrowLeft } from "lucide-react"
import { useTranslation } from "react-i18next"

/** Leads to the screen before this one. Goes above the screen's title. */
export function BackLink({ to }: { to: LinkProps["to"] }) {
  const { t } = useTranslation()
  return (
    <div className="mb-4">
      <Link to={to} aria-label={t("back")} className={iconButtonStyle()}>
        <ArrowLeft aria-hidden className="size-5" />
      </Link>
    </div>
  )
}
