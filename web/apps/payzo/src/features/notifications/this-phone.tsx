import { Switch } from "@payzo/ui/switch"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { type ReactNode, useRef } from "react"
import { useTranslation } from "react-i18next"
import { isInstalled } from "@/shared/installed"
import { whatItCan } from "@/shared/notifications/what-it-can"
import "./here-words"
import "./page-words"
import { useSwitchHere } from "./use-switch-here"

/** Notifications on this phone: the switch, or why there is none and what helps. */
export function ThisPhone({ howToAdd }: { howToAdd: ReactNode }) {
  const { t } = useTranslation()
  const { isOn, isBlocked, busy, problem, change } = useSwitchHere()

  switch (whatItCan()) {
    case "install-first":
      return (
        <>
          <p>
            {t("notify.here.installFirst")} {t("notify.here.installThen")}
          </p>
          {howToAdd}
        </>
      )
    case "nothing":
      return <p>{t("notify.here.nothing")}</p>
    default:
  }
  if (isOn === undefined)
    return (
      <Loading>
        <Skeleton className="h-11" />
      </Loading>
    )
  return (
    <>
      {isBlocked ? (
        <div role="alert">
          <h3 className="font-bold">{t("notify.here.blocked")}</h3>
          <p className="mt-1">
            {t(
              isInstalled()
                ? "notify.here.allowInApp"
                : "notify.here.allowInBrowser",
            )}
          </p>
        </div>
      ) : (
        <FocusMovesOn>
          <Switch
            label={t("notify.here.switch")}
            detail={t(
              busy && !isOn
                ? "notify.here.asking"
                : isOn
                  ? "notify.here.on"
                  : "notify.here.off",
            )}
            checked={isOn}
            busy={busy}
            onCheckedChange={change}
          />
        </FocusMovesOn>
      )}
      {problem ? (
        <p role="alert" className="font-bold text-danger">
          {problem}
        </p>
      ) : null}
    </>
  )
}

/** When the phone says no, the switch goes away, and a keyboard goes on from the content. */
function FocusMovesOn({ children }: { children: ReactNode }) {
  const place = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(place)
  return <div ref={place}>{children}</div>
}
