import { Card } from "@payzo/ui/card"
import { List, ListRow, Tile } from "@payzo/ui/list"
import { Link } from "@tanstack/react-router"
import { Bell } from "lucide-react"
import { useTranslation } from "react-i18next"
import { useThisPhone } from "@/shared/notifications/use-this-phone"
import "./me-words"

/** Leads to the notifications and the receipts by email. It says how this phone stands as soon as that is known. */
export function NotificationsRow() {
  const { t } = useTranslation()
  const { isOn } = useThisPhone()
  return (
    <Card className="p-2">
      <List>
        <ListRow
          render={<Link to="/me/notifications" />}
          start={<Tile icon={Bell} />}
          title={t("me.notifications.title")}
          detail={
            isOn === undefined
              ? null
              : t(isOn ? "me.notifications.on" : "me.notifications.off")
          }
          arrow
        />
      </List>
    </Card>
  )
}
