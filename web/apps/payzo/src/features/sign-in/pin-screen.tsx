import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { PinPad } from "@payzo/ui/pin-pad"
import { useTranslation } from "react-i18next"
import { useSignIn } from "@/shared/api/generated/sign-in"
import { recordProblem } from "@/shared/api/problem-of"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/step-words"
import { useSteps } from "./use-steps"

/** For somebody who has an account already. */
export function PinScreen() {
  const { t } = useTranslation()
  usePageTitle(t("signIn.pin.title"))
  const length = inDigits("6", useLook())
  const { finish, explain } = useSteps()
  const signIn = useSignIn()

  return (
    <>
      <TopRow back="/sign-in" />
      <PinPad
        autoFocus
        heading="h1"
        label={t("signIn.pin.title")}
        hint={t("signIn.pin.hint", { length })}
        onComplete={async (pin) => {
          try {
            await signIn.mutateAsync({ data: { pin } })
            await finish()
            return undefined
          } catch (error) {
            return explain(error)
          }
        }}
        onError={recordProblem}
      />
    </>
  )
}
