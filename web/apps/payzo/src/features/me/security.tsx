import { List, ListRow, Tile } from "@payzo/ui/list"
import { Card } from "@payzo/ui/card"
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
    <Card className="p-2">
      <h2 className="px-3 pt-3 text-base text-muted">
        {t("me.security.title")}
      </h2>
      <List>
        <ListRow
          render={<Link to="/me/face-id" />}
          start={<Tile icon={ScanFace} />}
          title={t("me.security.faceId")}
          detail={t(hasPasskey ? "me.security.on" : "me.security.off")}
          arrow
        />
        <ListRow
          render={<Link to="/me/pin" />}
          start={<Tile icon={KeyRound} />}
          title={t("me.security.pin")}
          arrow
        />
      </List>
    </Card>
  )
}
