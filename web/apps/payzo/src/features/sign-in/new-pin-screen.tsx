import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { PinPad } from "@payzo/ui/pin-pad"
import { useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import { useSignUp } from "@/shared/api/generated/sign-up"
import { recordProblem, refusalOf } from "@/shared/api/problem-of"
import { BackLink } from "@/shared/back-link"
import { usePageTitle } from "@/shared/page-title"
import { useSteps } from "./use-steps"

/** Two pads, one after the other, so nobody is locked out by a slip of the finger. */
export function NewPinScreen() {
  const { t } = useTranslation()
  usePageTitle(t("signIn.newPin.title"))
  const length = inDigits("6", useLook())
  const { finish, explain } = useSteps()
  const signUp = useSignUp()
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
      await signUp.mutateAsync({ data: { isAdult: true, pin } })
      await finish()
      return undefined
    } catch (error) {
      const message = await explain(error)
      if (message === undefined || refusalOf(error) !== "obvious-pin")
        return message
      chooseAgain(message)
      return undefined
    }
  }

  return (
    <>
      <BackLink to="/sign-in/age" />
      {repeating ? (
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
          label={t("signIn.newPin.title")}
          hint={t("signIn.newPin.hint", { length })}
          initialError={startAgain}
          onComplete={(pin) => {
            chosen.current = pin
            setRepeating(true)
            return Promise.resolve(undefined)
          }}
          onError={recordProblem}
        />
      )}
    </>
  )
}
