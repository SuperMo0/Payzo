import { Tab, TabBar } from "@payzo/ui/tab-bar"
import type { QueryClient } from "@tanstack/react-query"
import {
  createRootRouteWithContext,
  Link,
  Outlet,
  useMatch,
  useMatches,
} from "@tanstack/react-router"
import { ArrowRightLeft, House, List, ScanLine, User } from "lucide-react"
import { useLayoutEffect, useRef } from "react"
import { useTranslation } from "react-i18next"
import { useLock } from "@/shared/api/session"
import { OfflineNotice } from "@/shared/connection/offline-notice"
import { LockNotice } from "@/shared/lock-notice"
import { barComes, goOnFromBefore } from "@/shared/movement"

declare module "@tanstack/react-router" {
  interface StaticDataRouteOption {
    /** The bar isn't on this screen, nor on those inside of it. */
    hasNoBar?: boolean
  }
}

export const Route = createRootRouteWithContext<{ queryClient: QueryClient }>()(
  { component: Root },
)

const TABS = [
  { to: "/", name: "home", icon: House },
  { to: "/pay", name: "pay", icon: ArrowRightLeft },
  { to: "/scan", name: "scan", icon: ScanLine, main: true },
  { to: "/activity", name: "activity", icon: List },
  { to: "/me", name: "me", icon: User },
] as const

function Root() {
  const { t } = useTranslation()
  const signedIn = useMatch({
    from: "/_signed-in",
    shouldThrow: false,
    select: ({ status }) => status === "success",
  })
  const locked = useLock(({ locked }) => locked)
  const hasNoBar = useMatches({
    select: (matches) => matches.some(({ staticData }) => staticData.hasNoBar),
  })
  // The lock screen has the way out of it, and nothing else.
  const hasTabs = signedIn === true && !locked && !hasNoBar
  // On the steps of the sign-in, the first screen has shrunk to a bar that has no places yet.
  const signingIn = useMatch({
    from: "/_visitor/sign-in",
    shouldThrow: false,
    select: () => true,
  })
  const hasBar = hasTabs || signingIn === true
  const bar = useRef<HTMLElement>(null)
  useLayoutEffect(() => {
    if (hasTabs) goOnFromBefore(bar.current!)
  }, [hasTabs])
  const hadNoBar = useRef(false)
  useLayoutEffect(() => {
    if (hadNoBar.current && hasTabs) barComes(bar.current!)
    hadNoBar.current = hasNoBar
  }, [hasNoBar, hasTabs])
  return (
    <div className="relative isolate flex min-h-dvh flex-col overflow-clip">
      <main
        tabIndex={-1}
        className={`mx-auto flex w-full max-w-md grow flex-col p-3 outline-none ${hasBar ? "pb-[calc(--spacing(9))]" : ""}`}
      >
        <Outlet />
      </main>
      <div className="sticky bottom-0 z-20">
        {/* Always in the page, because screen readers only say what appears inside of it. Scan looks out of the bar. */}
        <div
          role="status"
          className={hasBar ? "not-empty:pb-[calc(--spacing(7))]" : ""}
        >
          <OfflineNotice />
          <LockNotice />
        </div>
        {hasTabs ? (
          <TabBar ref={bar} label={t("tabs.label")}>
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
        ) : signingIn ? (
          <div className="h-bar [@media(max-height:480px)]:h-0" />
        ) : (
          <div className="h-[env(safe-area-inset-bottom)]" />
        )}
      </div>
    </div>
  )
}
