import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link } from "@tanstack/react-router"
import { Landmark } from "lucide-react"
import type { ReactNode } from "react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import "./account-words"

/** Around a screen that is of no use without a bank account. Without one, it leads to linking it. */
export function NeedsBank({ children }: { children: ReactNode }) {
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
  if (accounts.data.length > 0) return children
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
