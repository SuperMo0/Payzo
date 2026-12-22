import { Button } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { useQuery } from "@tanstack/react-query"
import { useLocation, useNavigate } from "@tanstack/react-router"
import { ScanFace } from "lucide-react"
import { type ReactNode, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import {
  addExistingPasskey,
  addNewPasskey,
  getNewPasskeyOptions,
  removePasskey,
} from "@/shared/api/generated/me"
import type { NewPasskeyOptionsResponse } from "@/shared/api/generated/model"
import { refusalOf } from "@/shared/api/problem-of"
import { setHasPasskey, useLock } from "@/shared/api/session"
import { useErrorWords } from "@/shared/error-words"
import { usePageTitle } from "@/shared/page-title"
import { isMissingFile } from "@/shared/releases/missing-file"
import { takeSignUpApproval, withApproval } from "@/shared/proof/approval"
import { ApprovalPad } from "@/shared/proof/approval-pad"
import { canUsePasskeys } from "@/shared/proof/can-use-passkeys"
import { TopRow } from "@/shared/top-row"
import "./words"

declare module "@tanstack/react-router" {
  interface HistoryState {
    /** Somebody has just signed up, and is asked whether they want Face ID. */
    isNew?: boolean
  }
}

/** Turns Face ID or a fingerprint on or off for this phone. */
export function FaceIdScreen() {
  const { t } = useTranslation()
  usePageTitle(t("faceId.title"))
  const isNew = useLocation().state.isNew ?? false
  const navigate = useNavigate()
  const isOn = useLock(({ hasPasskey }) => hasPasskey)
  const { data: canTurnOn } = useQuery({
    queryKey: ["can-use-passkeys"],
    queryFn: canUsePasskeys,
  })
  const leave = () => navigate({ to: isNew ? "/" : "/me", replace: true })

  if (isOn) return <TurnOff onDone={leave} />
  if (canTurnOn === undefined)
    return (
      <>
        <TopRow back={isNew ? undefined : "/me"} />
        <Loading className="flex grow">
          <Skeleton className="grow rounded-panel bg-surface" />
        </Loading>
      </>
    )
  if (!canTurnOn) return <Explained text={t("faceId.missing")} />
  return <TurnOn isNew={isNew} onDone={leave} />
}

type StepsProps = { onDone: () => Promise<void> }

function TurnOn({ isNew, onDone }: StepsProps & { isNew: boolean }) {
  const { t } = useTranslation()
  const wordsFor = useErrorWords()
  const [step, setStep] = useState<"start" | "approve">("start")
  const [busy, setBusy] = useState(false)
  const [problem, setProblem] = useState<string>()
  /** The phone has a passkey for Payzo, so the next tap uses that one. */
  const [isHere, setIsHere] = useState(false)
  // Whoever closes the phone's question can open it again without approving once more.
  const asked = useRef<NewPasskeyOptionsResponse>(undefined)

  /** Answers whether it is turned on now. */
  const askPhone = async (approval: string | undefined) => {
    const { makePasskey, signWithPasskey } =
      await import("@/shared/proof/passkeys")
    asked.current ??= await getNewPasskeyOptions(withApproval(approval))
    const options = asked.current
    if (isHere && options.existing) {
      const passkey = await signWithPasskey(options.existing)
      if (passkey) await addExistingPasskey({ passkey })
      return passkey !== undefined
    }
    const passkey = await makePasskey(options.new)
    if (passkey === "exists") {
      setIsHere(true)
      return false
    }
    if (passkey) await addNewPasskey({ passkey })
    else setProblem(t("faceId.cancelled"))
    return passkey !== undefined
  }

  const turnOn = async (approval = takeSignUpApproval()) => {
    setStep("start")
    setBusy(true)
    setProblem(undefined)
    try {
      if (await askPhone(approval)) {
        setHasPasskey(true)
        await onDone()
      }
    } catch (error) {
      const refusal = refusalOf(error)
      asked.current = undefined // what the server refused is of no use any more
      if (refusal === "approval-needed") setStep("approve")
      else
        setProblem(
          refusal === "wrong-passkey" || isMissingFile(error)
            ? t("faceId.failed")
            : wordsFor(error),
        )
    }
    setBusy(false)
  }

  if (step === "approve")
    return (
      <>
        <TopRow back="/me" />
        <ApprovalPad what="addPasskey" onApproved={turnOn} />
      </>
    )
  return (
    <Explained
      text={t(isHere ? "faceId.alreadyHere" : "faceId.off")}
      problem={problem}
      withoutBack={isNew}
    >
      <Button wide busy={busy} onClick={() => void turnOn()}>
        {t(isHere ? "faceId.useIt" : "faceId.turnOn")}
      </Button>
      {isNew ? (
        <Button wide variant="secondary" onClick={() => void onDone()}>
          {t("faceId.notNow")}
        </Button>
      ) : null}
    </Explained>
  )
}

function TurnOff({ onDone }: StepsProps) {
  const { t } = useTranslation()
  const wordsFor = useErrorWords()
  const [step, setStep] = useState<"start" | "approve">("start")
  const [busy, setBusy] = useState(false)
  const [problem, setProblem] = useState<string>()

  const turnOff = async (approval?: string) => {
    setStep("start")
    setBusy(true)
    setProblem(undefined)
    try {
      await removePasskey(withApproval(approval))
      setHasPasskey(false)
      await onDone()
    } catch (error) {
      if (refusalOf(error) === "approval-needed") setStep("approve")
      else setProblem(wordsFor(error))
    }
    setBusy(false)
  }

  if (step === "approve")
    return (
      <>
        <TopRow back="/me" />
        <ApprovalPad what="removePasskey" onApproved={turnOff} />
      </>
    )
  return (
    <Explained text={t("faceId.on")} problem={problem}>
      <Button
        wide
        variant="secondary"
        busy={busy}
        onClick={() => void turnOff()}
      >
        {t("faceId.turnOff")}
      </Button>
    </Explained>
  )
}

function Explained({
  text,
  problem,
  withoutBack = false,
  children,
}: {
  text: string
  problem?: string
  withoutBack?: boolean
  /** The buttons. */
  children?: ReactNode
}) {
  const { t } = useTranslation()
  return (
    <>
      <TopRow back={withoutBack ? undefined : "/me"} />
      <EmptyState
        heading="h1"
        icon={ScanFace}
        title={t("faceId.title")}
        action={
          <>
            {problem ? (
              <p role="alert" className="text-center font-bold text-danger">
                {problem}
              </p>
            ) : null}
            {children}
          </>
        }
      >
        {text}
      </EmptyState>
    </>
  )
}
