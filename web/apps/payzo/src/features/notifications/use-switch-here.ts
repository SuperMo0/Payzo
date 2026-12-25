import { useState } from "react"
import { useTranslation } from "react-i18next"
import { refusalOf } from "@/shared/api/problem-of"
import { ServerError, UnreachableError } from "@/shared/api/send"
import { useErrorWords } from "@/shared/error-words"
import {
  isBusyElsewhere,
  switchOff,
  switchOn,
} from "@/shared/notifications/phone"
import { useThisPhone } from "@/shared/notifications/use-this-phone"
import { recordError } from "@/shared/telemetry/record-error"
import "./here-words"
import { hideOffer } from "./seen"

/** Switches notifications on and off for this phone, and says what became of it. */
export function useSwitchHere() {
  const { t } = useTranslation()
  const wordsFor = useErrorWords()
  const { isOn, isBlocked, isUnasked, pushKey, askAgain } = useThisPhone()
  const [busy, setBusy] = useState(false)
  const [failed, setFailed] = useState<{ wanted: boolean; words: string }>()

  const explain = (error: unknown) => {
    if (isBusyElsewhere(error)) return t("notify.here.elsewhere")
    if (refusalOf(error) === "unknown-push-service")
      return t("notify.here.unknownService")
    if (error instanceof ServerError || error instanceof UnreachableError)
      return wordsFor(error)
    recordError(error)
    return t("notify.here.failed")
  }

  const change = async (wanted: boolean) => {
    if (pushKey === undefined) return
    setBusy(true)
    setFailed(undefined)
    try {
      // Nothing may come before this: the browser asks only in the moment of the tap.
      const answer = await (wanted ? switchOn(pushKey) : switchOff())
      if (answer === "unanswered")
        setFailed({ wanted, words: t("notify.here.unanswered") })
      // Whoever doesn't want them needs no offer on Home. Whoever does gets it back if they ever end without their doing.
      else if (answer !== undefined) hideOffer()
      await askAgain()
    } catch (error) {
      setFailed({ wanted, words: explain(error) })
      void askAgain()
    }
    setBusy(false)
  }

  return {
    isOn,
    isBlocked,
    busy,
    /** The browser's own question is there now. */
    isAsking: busy || (busy && isUnasked),
    // An answer can get lost on the way back. If it turns out to have worked, nothing is wrong any more.
    problem: failed && failed.wanted !== isOn ? failed.words : undefined,
    change: (wanted: boolean) => void change(wanted),
  }
}
