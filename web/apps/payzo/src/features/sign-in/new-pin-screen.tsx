import { useTranslation } from "react-i18next"
import { useSignUp } from "@/shared/api/generated/sign-up"
import { BackLink } from "@/shared/back-link"
import { ChoosePin } from "@/shared/choose-pin"
import { usePageTitle } from "@/shared/page-title"
import { useSteps } from "./use-steps"

/** The last step for somebody new. */
export function NewPinScreen() {
  const { t } = useTranslation()
  usePageTitle(t("signIn.newPin.title"))
  const { finish, explain } = useSteps()
  const signUp = useSignUp()
  return (
    <>
      <BackLink to="/sign-in/age" />
      <ChoosePin
        title={t("signIn.newPin.title")}
        onChosen={async (pin) => {
          const { approval } = await signUp.mutateAsync({
            data: { isAdult: true, pin },
          })
          await finish(approval)
        }}
        explain={explain}
      />
    </>
  )
}
