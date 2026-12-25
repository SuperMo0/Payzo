import { Switch } from "@payzo/ui/switch"
import type { ReactNode } from "react"
import { useTranslation } from "react-i18next"
import { isInstalled } from "@/shared/installed"
import { FocusMovesOn } from "@/shared/focus-moves-on"
import { whatItCan } from "@/shared/notifications/what-it-can"
import "./here-words"
import "./page-words"
import { useSwitchHere } from "./use-switch-here"

/** Notifications on this phone: the switch, or why there is none and what helps. */
export function ThisPhone({ howToAdd }: { howToAdd: ReactNode }) {
  const { t } = useTranslation()
  const { isOn, isBlocked, busy, isAsking, problem, change } = useSwitchHere()
  const now = isAsking ? "asking" : isOn ? "on" : "off"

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
            // All three lie on top of each other, so that nothing below moves when another one shows.
            detail={
              <span className="grid">
                {(["off", "asking", "on"] as const).map((one) => (
                  <span
                    key={one}
                    className={`col-start-1 row-start-1 ${one === now ? "" : "invisible"}`}
                  >
                    {t(`notify.here.${one}`)}
                  </span>
                ))}
              </span>
            }
            checked={isOn === true}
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
