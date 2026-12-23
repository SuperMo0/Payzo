import { Button } from "@payzo/ui/button"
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
          detail={<bdi dir="ltr">{inDigits("0944 123 456", look)}</bdi>}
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
        <div className="p-3">
          <p role="status">{t("pay.whom.failed")}</p>
          <Button
            variant="secondary"
            className="mt-3"
            busy={paid.isFetching}
            onClick={() => void paid.refetch()}
          >
            {t(paid.isFetching ? "error.retrying" : "error.retry", {
              ns: "ui",
            })}
          </Button>
        </div>
      ) : (
        <Loading>
          <Skeleton className="m-3 h-11" />
          <Skeleton className="m-3 h-11" />
        </Loading>
      )}
    </Card>
  )
}
