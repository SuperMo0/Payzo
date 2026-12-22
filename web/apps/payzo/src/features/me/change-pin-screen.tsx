import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { Link } from "@tanstack/react-router"
import { Check } from "lucide-react"
import { useState } from "react"
import { useTranslation } from "react-i18next"
import { changePin } from "@/shared/api/generated/me"
import { refusalOf } from "@/shared/api/problem-of"
import { UnreachableError } from "@/shared/api/send"
import { ChoosePin } from "@/shared/choose-pin"
import { useErrorWords } from "@/shared/error-words"
import { usePageTitle } from "@/shared/page-title"
import { withApproval } from "@/shared/proof/approval"
import { ApprovalPad } from "@/shared/proof/approval-pad"
import { TopRow } from "@/shared/top-row"
import "./words"

type Step =
  | { name: "approve"; why?: string }
  | { name: "choose"; approval: string }
  | { name: "done" }

/** First an approval, so that a wrong PIN shows at once, and then the new PIN, typed twice. */
export function ChangePinScreen() {
  const { t } = useTranslation()
  usePageTitle(t("changePin.title"))
  const wordsFor = useErrorWords()
  const [step, setStep] = useState<Step>({ name: "approve" })

  if (step.name === "done")
    return (
      <>
        <TopRow />
        <EmptyState
          heading="h1"
          icon={Check}
          title={t("changePin.done")}
          action={
            <Link
              to="/me"
              className={buttonStyle({ variant: "strong", wide: true })}
            >
              {t("changePin.back")}
            </Link>
          }
        >
          {t("changePin.doneText")}
        </EmptyState>
      </>
    )
  return (
    <>
      <TopRow back="/me" />
      {step.name === "approve" ? (
        <ApprovalPad
          what="changePin"
          why={step.why}
          onApproved={(approval) => {
            setStep({ name: "choose", approval })
          }}
        />
      ) : (
        <ChoosePin
          title={t("changePin.new")}
          onChosen={async (pin) => {
            await changePin({ pin }, withApproval(step.approval))
            setStep({ name: "done" })
          }}
          explain={(error) => {
            // The approval is used up, or nobody knows whether it is.
            const isLost = error instanceof UnreachableError
            if (!isLost && refusalOf(error) !== "approval-needed")
              return Promise.resolve(wordsFor(error))
            const why = isLost ? t("changePin.unsure") : wordsFor(error)
            setStep({ name: "approve", why })
            return Promise.resolve(undefined)
          }}
        />
      )}
    </>
  )
}
