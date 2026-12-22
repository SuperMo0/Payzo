import { Button, IconButton } from "@payzo/ui/button"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { ArrowDownToLine, type LucideIcon, WifiOff, X } from "lucide-react"
import { type ReactNode, useRef } from "react"
import { useTranslation } from "react-i18next"
import { useConnection } from "./connection/connection"
import { decideLater, loadNewRelease, useNewRelease } from "./releases/releases"

/** One line above the tabs, on every screen: there is no internet, or a new release is ready. */
export function AppStatus() {
  const { t } = useTranslation()
  const offline = useConnection(({ offline }) => offline)
  const newRelease = useNewRelease(({ ready, later }) => ready && !later)
  return (
    // Always in the page, because screen readers only say what appears inside of it.
    <div role="status">
      {offline ? (
        <Line icon={WifiOff}>
          <p className="min-w-0 flex-1">{t("offline")}</p>
        </Line>
      ) : newRelease ? (
        <UpdateOffer />
      ) : null}
    </div>
  )
}

function UpdateOffer() {
  const { t } = useTranslation()
  const loading = useNewRelease(({ loading }) => loading)
  const offer = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(offer)
  return (
    <div ref={offer}>
      <Line icon={ArrowDownToLine}>
        <div className="flex min-w-0 flex-1 flex-wrap items-center gap-2">
          <p className="me-auto">{t("update.ready")}</p>
          <Button
            variant="secondary"
            busy={loading}
            className="text-sm"
            onClick={loadNewRelease}
          >
            {t("update.load")}
          </Button>
        </div>
        <IconButton
          icon={X}
          label={t("update.later")}
          className="-me-3 bg-transparent"
          disabled={loading}
          onClick={decideLater}
        />
      </Line>
    </div>
  )
}

const Line = ({
  icon: Icon,
  children,
}: {
  icon: LucideIcon
  children: ReactNode
}) => (
  <div className="panel">
    <div className="mx-auto flex max-w-md items-center gap-3 px-6 py-3 text-sm">
      <Icon aria-hidden className="size-5 shrink-0" />
      {children}
    </div>
  </div>
)
