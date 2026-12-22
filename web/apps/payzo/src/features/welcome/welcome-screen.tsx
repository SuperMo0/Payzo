import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { useTranslation } from "react-i18next"
import { useGetWelcome } from "@/shared/api/generated/payzo"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { usePageTitle } from "@/shared/page-title"
import { Welcome } from "./welcome"

export function WelcomeScreen() {
  const { t } = useTranslation()
  usePageTitle()
  return (
    <>
      <p className="font-heading text-lg font-semibold text-brand-text">
        {t("appName")}
      </p>
      <WelcomeContent />
    </>
  )
}

function WelcomeContent() {
  const welcome = useGetWelcome()
  const error = useLastError(welcome)

  if (welcome.data) return <Welcome message={welcome.data.message} />

  if (error) {
    return (
      <div className="flex grow flex-col justify-center">
        <ErrorState
          problem={problemOf(error)}
          retrying={welcome.isFetching}
          onRetry={() => void welcome.refetch()}
        />
      </div>
    )
  }

  return (
    <Loading className="flex flex-col pt-8">
      <Skeleton className="h-11 w-64" />
      <Skeleton className="mt-3 h-6 w-full" />
      <Skeleton className="mt-8 h-40 rounded-lg" />
      <Skeleton className="mt-4 h-24 rounded-lg" />
    </Loading>
  )
}
