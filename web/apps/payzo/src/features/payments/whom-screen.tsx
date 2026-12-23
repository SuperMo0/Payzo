import { Card } from "@payzo/ui/card"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { List, ListRow, Tile } from "@payzo/ui/list"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link } from "@tanstack/react-router"
import { Smartphone } from "lucide-react"
import { useTranslation } from "react-i18next"
import { useGetPeoplePaid } from "@/shared/api/generated/recipients"
import { useLastError } from "@/shared/api/use-last-error"
import { QuietError } from "@/shared/quiet-error"
import { Screen } from "@/shared/screen"
import { growsFromHere } from "./list-movement"
import "./pay-words"

/** To whom? By phone number, or somebody they have paid before. Payzo names and bank accounts come with #38. */
export function WhomScreen() {
  const { t } = useTranslation()
  const look = useLook()
  return (
    <Screen title={t("pay.whom.title")}>
      <List>
        <ListRow
          onItsOwn
          render={<Link {...growsFromHere} to="/pay/phone" />}
          start={<Tile icon={Smartphone} />}
          title={t("pay.whom.phone")}
          // With other spaces, the groups would change places in Arabic digits.
          detail={
            <bdi dir="ltr">{inDigits("0944\u00a0123\u00a0456", look)}</bdi>
          }
          arrow
        />
      </List>
      <PeoplePaid />
    </Screen>
  )
}

function PeoplePaid() {
  const { t } = useTranslation()
  const paid = useGetPeoplePaid()
  const error = useLastError(paid)
  const people = paid.data?.people
  return (
    <Card className="mt-2 px-2 pt-4 pb-2">
      <h2 className="px-3 text-base text-muted">{t("pay.whom.before")}</h2>
      {people?.length ? (
        <List>
          {people.map(({ name, lastPayment }) => (
            <ListRow
              key={lastPayment}
              render={
                <Link
                  {...growsFromHere}
                  to="/pay/again/$payment"
                  params={{ payment: lastPayment }}
                />
              }
              title={<bdi>{name}</bdi>}
              arrow
            />
          ))}
        </List>
      ) : people ? (
        <p className="px-3 pt-1 pb-3">{t("pay.whom.nobody")}</p>
      ) : error ? (
        <QuietError query={paid}>{t("pay.whom.failed")}</QuietError>
      ) : (
        <Loading>
          <Skeleton className="m-3 h-11" />
          <Skeleton className="m-3 h-11" />
        </Loading>
      )}
    </Card>
  )
}
