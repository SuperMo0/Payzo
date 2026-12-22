import { Tab, TabBar } from "@payzo/ui/tab-bar"
import { TestMoney } from "@payzo/ui/test-money"
import type { QueryClient } from "@tanstack/react-query"
import {
  createRootRouteWithContext,
  Link,
  Outlet,
  useMatch,
} from "@tanstack/react-router"
import { CircleUser, House, ReceiptText, ScanLine, Send } from "lucide-react"
import { useTranslation } from "react-i18next"
import { useLock } from "@/shared/api/session"
import { OfflineNotice } from "@/shared/connection/offline-notice"
import { LockNotice } from "@/shared/lock-notice"
import { useMoney } from "@/shared/money"

export const Route = createRootRouteWithContext<{ queryClient: QueryClient }>()(
  { component: Root },
)

const TABS = [
  { to: "/", name: "home", icon: House },
  { to: "/pay", name: "pay", icon: Send },
  { to: "/scan", name: "scan", icon: ScanLine, main: true },
  { to: "/activity", name: "activity", icon: ReceiptText },
  { to: "/me", name: "me", icon: CircleUser },
] as const

function Root() {
  const { t } = useTranslation()
  const isTest = useMoney(({ isTest }) => isTest)
  const signedIn = useMatch({
    from: "/_signed-in",
    shouldThrow: false,
    select: ({ status }) => status === "success",
  })
  const locked = useLock(({ locked }) => locked)
  return (
    <div className="flex min-h-dvh flex-col">
      {isTest ? (
        <header>
          <TestMoney />
        </header>
      ) : null}
      <main
        tabIndex={-1}
        className="mx-auto flex w-full max-w-md grow flex-col p-6 outline-none"
      >
        <Outlet />
      </main>
      <div className="sticky bottom-0">
        {/* Always in the page, because screen readers only say what appears inside of it. */}
        <div role="status">
          <OfflineNotice />
          <LockNotice />
        </div>
        {signedIn && !locked ? (
          <TabBar label={t("tabs.label")}>
            {TABS.map(({ to, name, ...tab }) => (
              <Tab
                key={to}
                render={<Link to={to} activeOptions={{ exact: to === "/" }} />}
                {...tab}
              >
                {t(`tabs.${name}`)}
              </Tab>
            ))}
          </TabBar>
        ) : null}
      </div>
    </div>
  )
}
