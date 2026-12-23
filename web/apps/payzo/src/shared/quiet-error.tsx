import { Button } from "@payzo/ui/button"
import type { ReactNode } from "react"
import { useTranslation } from "react-i18next"

type QuietErrorProps = {
  query: { isFetching: boolean; refetch: () => unknown }
  children: ReactNode
}

/**
 * For a part of a screen that couldn't be loaded. It is said quietly: nobody tapped anything, and without a connection the screen
 * says so already.
 */
export function QuietError({ query, children }: QuietErrorProps) {
  const { t } = useTranslation("ui")
  return (
    <div className="p-3">
      <p role="status">{children}</p>
      <Button
        variant="secondary"
        className="mt-3"
        busy={query.isFetching}
        onClick={() => {
          query.refetch()
        }}
      >
        {t(query.isFetching ? "error.retrying" : "error.retry")}
      </Button>
    </div>
  )
}
