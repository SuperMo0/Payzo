import { Avatar, List, ListRow } from "@payzo/ui/list"
import { Link } from "@tanstack/react-router"
import { KeyRound, ScanFace } from "lucide-react"
import { useTranslation } from "react-i18next"
import { useLock } from "@/shared/api/session"
import "./me-words"

/** How this phone gets into Payzo. */
export function Security() {
  const { t } = useTranslation()
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  return (
    <div>
      <h2 className="text-sm">{t("me.security.title")}</h2>
      <List className="mt-1">
        <ListRow
          render={<Link to="/me/face-id" />}
          start={<Avatar icon={ScanFace} />}
          title={t("me.security.faceId")}
          detail={t(hasPasskey ? "me.security.on" : "me.security.off")}
          arrow
        />
        <ListRow
          render={<Link to="/me/pin" />}
          start={<Avatar icon={KeyRound} />}
          title={t("me.security.pin")}
          arrow
        />
      </List>
    </div>
  )
}
