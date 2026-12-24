import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link } from "@tanstack/react-router"
import { Landmark } from "lucide-react"
import type { ComponentProps, ReactNode } from "react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { Screen } from "@/shared/screen"
import "@/shared/i18n/customer-words"
import "./account-words"
import "./waiting-words"

type NeedsBankProps = {
  /** For a screen that has its own first row: what stands there while this one is in its place. */
  title?: string
  back?: ComponentProps<typeof Screen>["back"]
  children: ReactNode
}

/** Around a screen that is of no use without a bank account. Without one, it leads to linking it. */
export function NeedsBank({ title, back, children }: NeedsBankProps) {
  const accounts = useGetLinkedAccounts()
  if (accounts.data?.length) return children
  const instead = <NoBank />
  return title ? (
    <Screen title={title} back={back}>
      {instead}
    </Screen>
  ) : (
    instead
  )
}

/** No bank, or nobody knows yet whether there is one. */
function NoBank() {
  const { t } = useTranslation()
  const accounts = useGetLinkedAccounts()
  const error = useLastError(accounts)
  if (error)
    return (
      <ErrorState
        problem={problemOf(error)}
        retrying={accounts.isFetching}
        onRetry={() => void accounts.refetch()}
      />
    )
  if (!accounts.data)
    return (
      <Loading className="flex grow">
        <Skeleton className="grow rounded-panel bg-surface" />
      </Loading>
    )
  return (
    <EmptyState
      icon={Landmark}
      title={t("needsBank.title")}
      action={
        <Link to="/link" className={buttonStyle({ wide: true })}>
          {t("home.link.button")}
        </Link>
      }
    >
      {t("needsBank.text")}
    </EmptyState>
  )
}
