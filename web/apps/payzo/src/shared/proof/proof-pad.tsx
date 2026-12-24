import { Button } from "@payzo/ui/button"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { PinPad } from "@payzo/ui/pin-pad"
import { ScanFace } from "lucide-react"
import { useEffect, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import type { Proof } from "@/shared/api/generated/model"
import { recordProblem, refusalOf } from "@/shared/api/problem-of"
import { setHasPasskey, useLock } from "@/shared/api/session"
import { useErrorWords } from "@/shared/error-words"
import { isMissingFile } from "@/shared/releases/missing-file"
import { recordError } from "@/shared/telemetry/record-error"
import "@/shared/i18n/customer-words"

const loadPasskeys = () => import("./passkeys")

type ProofPadProps = {
  /** The screen's title, where Face ID is turned on. */
  title: string
  /** The words on the button for it. */
  passkeyLabel: string
  /** The screen's title where only the PIN is left. */
  pinTitle: string
  /** Below the dots of the PIN. */
  hint?: string
  /** Why the person is here again. */
  initialError?: string
  /** Asks the server for what the phone has to sign. Undefined if there is nothing to sign any more, and another screen comes. */
  askForPasskey: () => Promise<{ options?: unknown } | undefined>
  /** Sends the proof. If it was right, the next screen takes the place of this one. */
  onProof: (proof: Proof) => Promise<unknown>
}

/**
 * Asks somebody who is signed in to show that it is them: one button for Face ID or a fingerprint, if
 * it is turned on for this phone, and always the PIN.
 */
export function ProofPad({
  title,
  passkeyLabel,
  pinTitle,
  hint,
  initialError,
  askForPasskey,
  onProof,
}: ProofPadProps) {
  const { t } = useTranslation()
  const wordsFor = useErrorWords()
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  const [asking, setAsking] = useState(false)
  const [problem, setProblem] = useState(hasPasskey ? initialError : undefined)
  const screen = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(screen)
  // It takes the place of another screen, so people who use a keyboard or a screen reader start here.
  // Where there is only the PIN, the pad does the same.
  const hadPasskey = useRef(hasPasskey)
  useEffect(() => {
    if (!hadPasskey.current) return
    screen.current?.focus({ preventScroll: true })
    // Ready before the tap. If it doesn't arrive, it is asked for again then.
    loadPasskeys().catch(() => undefined)
  }, [])

  const explain = (error: unknown) => {
    if (isMissingFile(error)) {
      recordError(error)
      return t("proof.cancelled")
    }
    const words = wordsFor(error)
    const refusal = refusalOf(error)
    const onlyThePin =
      refusal === "too-many-pins" || refusal === "sign-in-again"
    return onlyThePin && hasPasskey
      ? `${words} ${t("proof.passkeyInstead")}`
      : words
  }

  const askPhone = async () => {
    setAsking(true)
    setProblem(undefined)
    try {
      const { signWithPasskey } = await loadPasskeys()
      const asked = await askForPasskey()
      if (asked) {
        const passkey = await signWithPasskey(asked.options)
        if (passkey) await onProof({ passkey })
        else setProblem(t("proof.cancelled"))
      }
    } catch (error) {
      setProblem(explain(error))
      // Turned off in another tab. The PIN is still there, and says so.
      if (refusalOf(error) === "no-passkey") setHasPasskey(false)
    }
    setAsking(false)
  }

  return (
    <div ref={screen} tabIndex={-1} className="flex grow flex-col outline-none">
      <PinPad
        autoFocus={!hasPasskey}
        heading={hasPasskey ? "h2" : "h1"}
        label={hasPasskey ? t("proof.orPin") : pinTitle}
        hint={hint}
        initialError={hasPasskey ? undefined : initialError}
        onComplete={async (pin) => {
          setProblem(undefined)
          try {
            await onProof({ pin })
            return undefined
          } catch (error) {
            return explain(error)
          }
        }}
        onError={recordProblem}
      >
        {hasPasskey || problem ? (
          <>
            {hasPasskey ? (
              <h1 className="px-2 pb-4 text-2xl">{title}</h1>
            ) : null}
            {/* What went wrong stands above the button, where there is room, so the button stays in its place. */}
            <div className="mt-auto flex flex-col gap-3">
              {problem ? (
                <p role="alert" className="px-2 font-bold text-danger">
                  {problem}
                </p>
              ) : null}
              {/* Not orange: that is for the digits of the PIN. */}
              {hasPasskey ? (
                <Button
                  wide
                  variant="strong"
                  busy={asking}
                  onClick={() => void askPhone()}
                >
                  {asking ? null : <ScanFace aria-hidden />}
                  {passkeyLabel}
                </Button>
              ) : null}
            </div>
          </>
        ) : undefined}
      </PinPad>
    </div>
  )
}
