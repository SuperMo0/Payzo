import { Button, buttonStyle } from "@payzo/ui/button"
import { Link } from "@tanstack/react-router"
import { ArrowDownLeft, ArrowUpRight } from "lucide-react"
import { useTranslation } from "react-i18next"
import { useOffline } from "@/shared/connection/connection"
import "@/shared/i18n/customer-words"

/** On Home: the two things people come for. */
export function SendAndReceive() {
  const { t } = useTranslation()
  const isOffline = useOffline()
  return (
    // With large text, one below the other.
    <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,8.5em),1fr))] gap-2">
      {isOffline && document.hidden ? (
        // Nothing is sent without a connection, and nothing is kept to be sent later. The line above the bar says why.
        <Button wide disabled className="lowest:min-h-13">
          <ArrowUpRight aria-hidden />
          {t("home.send")}
        </Button>
      ) : (
        <Link
          to="/pay"
          className={`${buttonStyle({ wide: true })} lowest:min-h-13`}
        >
          <ArrowUpRight aria-hidden />
          {t("home.send")}
        </Link>
      )}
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
