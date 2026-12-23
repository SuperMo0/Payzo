import { buttonStyle } from "@payzo/ui/button"
import { Link } from "@tanstack/react-router"
import { ArrowDownLeft, ArrowUpRight } from "lucide-react"
import { useTranslation } from "react-i18next"

/** On Home: the two things people come for. */
export function SendAndReceive() {
  const { t } = useTranslation()
  return (
    // With large text, one below the other.
    <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,8.5em),1fr))] gap-2">
      <Link
        to="/pay"
        className={`${buttonStyle({ wide: true })} lowest:min-h-13`}
      >
        <ArrowUpRight aria-hidden />
        {t("home.send")}
      </Link>
      <Link
        to="/receive"
        className={`${buttonStyle({ variant: "secondary", wide: true })} lowest:min-h-13`}
      >
        <ArrowDownLeft aria-hidden />
        {t("home.receive")}
      </Link>
    </div>
  )
}
