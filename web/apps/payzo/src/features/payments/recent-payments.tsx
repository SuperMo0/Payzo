import { Card } from "@payzo/ui/card"
import { List, ListRow, Tile } from "@payzo/ui/list"
import { List as ListIcon } from "lucide-react"
import { useTranslation } from "react-i18next"

/** On Home: the latest payments. Until there are any (#34), a row in their place says what will be here. */
export function RecentPayments() {
  const { t } = useTranslation()
  return (
    <Card className="mt-4 px-2 pt-4 pb-2 lowest:mt-3 lowest:pt-3">
      <h2 className="px-3 text-base text-muted lowest:text-sm">
        {t("home.recent")}
      </h2>
      <List>
        <ListRow
          start={<Tile icon={ListIcon} />}
          title={t("activity.title")}
          detail={t("activity.text")}
        />
      </List>
    </Card>
  )
}
