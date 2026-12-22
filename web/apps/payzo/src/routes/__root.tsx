import type { QueryClient } from "@tanstack/react-query"
import { createRootRouteWithContext, Outlet } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"

export const Route = createRootRouteWithContext<{ queryClient: QueryClient }>()(
  { component: Root },
)

function Root() {
  const { t } = useTranslation()
  return (
    <div className="flex min-h-dvh flex-col p-6">
      <header className="text-center text-xl font-bold text-brand-text">
        {t("appName")}
      </header>
      <main
        tabIndex={-1}
        className="flex grow flex-col items-center justify-center outline-none"
      >
        <Outlet />
      </main>
    </div>
  )
}
