import { Card } from "@payzo/ui/card"
import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { type ReactNode, useId, useState } from "react"
import { useTranslation } from "react-i18next"
import { useGetNotifications } from "@/shared/api/generated/notifications"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { FocusMovesOn } from "@/shared/focus-moves-on"
import { ASK, useThisPhone } from "@/shared/notifications/use-this-phone"
import { Screen } from "@/shared/screen"
import { AddAddress, type Draft } from "./add-address"
import { Kinds } from "./kinds"
import "./page-words"
import { Receipts } from "./receipts"
import { ThisPhone } from "./this-phone"

/** How often to ask what became of the code for a new address. */
const ASK_EVERY_MS = 3_000

/** In Me: notifications on this phone, what they are about, and receipts by email. */
export function NotificationsScreen({
  howToAdd,
}: {
  /** The way to add the app to the home screen. An iPhone shows notifications only there. */
  howToAdd: ReactNode
}) {
  const { t } = useTranslation()
  const notifications = useGetNotifications({
    query: {
      ...ASK,
      refetchInterval: ({ state }) =>
        state.data?.newEmail?.code === "onItsWay" ? ASK_EVERY_MS : false,
    },
  })
  const error = useLastError(notifications)
  /** An address that somebody is adding. It is only in this page's memory, until the server has it. */
  const [draft, setDraft] = useState<Draft>()
  const [wasAdded, setWasAdded] = useState(false)
  const { data } = notifications
  // The browser answers a moment after the server or before it. The page waits for both, so that nothing moves under a finger.
  const { isOn } = useThisPhone()

  if (draft && data)
    return (
      <FocusMovesOn className="contents">
        <AddAddress
          draft={draft}
          now={
            data.email?.takesMail && data.email.getsReceipts
              ? data.email.address
              : undefined
          }
          askAgain={async () => (await notifications.refetch()).data}
          onAdded={() => {
            setWasAdded(true)
            setDraft(undefined)
          }}
          onLeave={() => {
            setDraft(undefined)
          }}
        />
      </FocusMovesOn>
    )
  return (
    <Screen title={t("notify.title")} back="/me">
      {data && isOn !== undefined ? (
        <div className="flex flex-col gap-3">
          <Part title={t("notify.here.title")}>
            <ThisPhone howToAdd={howToAdd} />
          </Part>
          <Part title={t("notify.kinds.title")}>
            <Kinds
              now={data}
              isOnHere={isOn}
              askAgain={() => notifications.refetch()}
            />
          </Part>
          <Part title={t("notify.receipts.title")}>
            <Receipts
              email={data.email}
              newEmail={data.newEmail}
              asOf={notifications.dataUpdatedAt}
              wasAdded={wasAdded}
              askAgain={() => notifications.refetch()}
              onAdd={setDraft}
            />
          </Part>
        </div>
      ) : error ? (
        <ErrorState
          problem={problemOf(error)}
          retrying={notifications.isFetching}
          onRetry={() => void notifications.refetch()}
        />
      ) : (
        <Loading className="flex flex-col gap-3">
          <Skeleton className="h-32 rounded-panel bg-surface" />
          <Skeleton className="h-60 rounded-panel bg-surface" />
          <Skeleton className="h-44 rounded-panel bg-surface" />
        </Loading>
      )}
    </Screen>
  )
}

function Part({ title, children }: { title: string; children: ReactNode }) {
  const id = useId()
  return (
    <section aria-labelledby={id}>
      <Card className="flex flex-col gap-4">
        <h2 id={id} className="text-base text-muted">
          {title}
        </h2>
        {children}
      </Card>
    </section>
  )
}
