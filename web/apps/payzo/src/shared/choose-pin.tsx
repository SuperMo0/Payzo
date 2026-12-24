import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { PinPad } from "@payzo/ui/pin-pad"
import { useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import { recordProblem, refusalOf } from "@/shared/api/problem-of"
import "@/shared/i18n/step-words"

type ChoosePinProps = {
  title: string
  /** Sends the PIN that was typed twice. If it was accepted, the next screen takes the place of this one. */
  onChosen: (pin: string) => Promise<void>
  /** The words for what went wrong, or nothing if another screen comes. */
  explain: (error: unknown) => Promise<string | undefined>
}

/** Two pads, one after the other, so nobody is locked out by a slip of the finger. */
export function ChoosePin({ title, onChosen, explain }: ChoosePinProps) {
  const { t } = useTranslation()
  const length = inDigits("6", useLook())
  const chosen = useRef("")
  const [repeating, setRepeating] = useState(false)
  const [startAgain, setStartAgain] = useState<string>()

  const chooseAgain = (reason: string) => {
    chosen.current = ""
    setStartAgain(reason)
    setRepeating(false)
  }

  const repeat = async (pin: string) => {
    if (pin !== chosen.current) {
      chooseAgain(t("signIn.newPin.different"))
      return undefined
    }
    try {
      await onChosen(pin)
      return undefined
    } catch (error) {
      const message = await explain(error)
      if (message === undefined || refusalOf(error) !== "obvious-pin")
        return message
      chooseAgain(message)
      return undefined
    }
  }

  return repeating ? (
    <PinPad
      key="repeat"
      autoFocus
      heading="h1"
      label={t("signIn.newPin.repeat")}
      onComplete={repeat}
      onError={recordProblem}
    />
  ) : (
    <PinPad
      key="choose"
      autoFocus
      heading="h1"
      label={title}
      hint={t("signIn.newPin.hint", { length })}
      initialError={startAgain}
      onComplete={(pin) => {
        chosen.current = pin
        setRepeating(true)
        return Promise.resolve(undefined)
      }}
      onError={recordProblem}
    />
  )
}
