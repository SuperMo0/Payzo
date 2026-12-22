import { buttonStyle } from "@payzo/ui/button"
import { Link } from "@tanstack/react-router"
import { ArrowDownLeft, ArrowUpRight } from "lucide-react"
import { useTranslation } from "react-i18next"

/** On Home: the two things people come for. */
export function SendAndReceive() {
  const { t } = useTranslation()
  return (
    <div className="grid grid-cols-2 gap-2">
      <Link to="/pay" className={buttonStyle({ wide: true })}>
        <ArrowUpRight aria-hidden />
        {t("home.send")}
      </Link>
      <Link
        to="/receive"
        className={buttonStyle({ variant: "secondary", wide: true })}
      >
        <ArrowDownLeft aria-hidden />
        {t("home.receive")}
      </Link>
    </div>
  )
}
