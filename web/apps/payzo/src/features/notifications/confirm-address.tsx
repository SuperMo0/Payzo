import { useCountdown } from "@mantine/hooks"
import { Button } from "@payzo/ui/button"
import { CodeField } from "@payzo/ui/code-field"
import { Form } from "@payzo/ui/form"
import { addressText, countdownText, waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useEffect, useId, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import * as z from "zod/mini"
import type { NewEmailResponse } from "@/shared/api/generated/model"
import {
  askForNewEmailCode,
  checkEmailCode,
} from "@/shared/api/generated/notifications"
import { refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { useErrorWords } from "@/shared/error-words"
import "./page-words"

const Typed = z.object({ code: z.string().check(z.length(6)) })

/** A new address, and the code that went there. Until somebody types it, nothing else goes to this address. */
export function ConfirmAddress({
  newEmail: { address, code: state, askAgainInSeconds },
  asOf,
  withFocus,
  askAgain,
  onNews,
}: {
  newEmail: NewEmailResponse
  /** When the server has said so. */
  asOf: number
  /** Somebody has just added it, so they go on here. */
  withFocus: boolean
  askAgain: () => Promise<unknown>
  /** Says what has just worked, or nothing any more. */
  onNews: (news?: string) => void
}) {
  const { t } = useTranslation()
  const look = useLook()
  const wordsFor = useErrorWords()
  const field = useRef<HTMLInputElement>(null)
  const textId = useId()
  const [code, setCode] = useState("")
  const [doing, setDoing] = useState<"check" | "new">()
  const [wrong, setWrong] = useState<{ code?: string }>({})
  /** Has nothing to do with the code, so the same one can be sent again. */
  const [problem, setProblem] = useState<string>()
  const { count } = useCountdown({
    targetDate: asOf + askAgainInSeconds * 1000,
  })
  const secondsLeft = Math.ceil(count / 1000)
  const canType = state === "onItsWay" || state === "sent"

  useEffect(() => {
    if (withFocus) field.current?.focus()
  }, [withFocus])

  /** Somebody was quicker, such as the same person on another phone. Then the page shows how things stand. */
  const isOver = (error: unknown) => refusalOf(error) === "no-new-email"

  const check = async (code: string) => {
    onNews()
    setProblem(undefined)
    const { data } = Typed.safeParse({ code })
    if (!data) {
      setWrong({ code: t("notify.code.incomplete") })
      return
    }
    setDoing("check")
    try {
      await checkEmailCode(data)
      onNews(t("notify.receipts.confirmed"))
      await askAgain()
    } catch (error) {
      const refusal = refusalOf(error)
      if (refusal === "wrong-code" || refusal === "unusable-code") {
        setCode("") // it is worth nothing now
        setWrong({
          code: t(
            refusal === "wrong-code"
              ? "notify.code.wrong"
              : "notify.code.unusable",
          ),
        })
      } else if (!isOver(error)) setProblem(wordsFor(error))
      void askAgain()
    }
    setDoing(undefined)
  }

  const askForNew = async () => {
    onNews()
    setProblem(undefined)
    setDoing("new")
    try {
      await askForNewEmailCode()
      setCode("")
      setWrong({})
      onNews(t("notify.code.newSent"))
      await askAgain()
      field.current?.focus()
    } catch (error) {
      if (refusalOf(error) === "too-many-email-codes") {
        const seconds =
          error instanceof ServerError ? error.retryAfterSeconds : undefined
        setProblem(
          t("notify.address.tooMany", { wait: waitText(seconds ?? 60, look) }),
        )
      } else if (!isOver(error)) setProblem(wordsFor(error))
      void askAgain()
    }
    setDoing(undefined)
  }

  return (
    <>
      <p id={textId} className="wrap-anywhere">
        {t(`notify.code.${state}`, { address: addressText(address) })}
      </p>
      {canType ? (
        <Form errors={wrong} onFormSubmit={() => void check(code)}>
          <CodeField
            ref={field}
            aria-describedby={textId}
            label={t("notify.code.label")}
            error={wrong.code}
            readOnly={doing === "check"}
            value={code}
            onValueChange={(code) => {
              setCode(code)
              setWrong({})
            }}
            onComplete={(code) => void check(code)}
          />
          <Button type="submit" busy={doing === "check"}>
            {t("notify.code.check")}
          </Button>
          <p className="text-sm">{t("notify.code.nothing")}</p>
        </Form>
      ) : null}
      {problem ? (
        <p role="alert" className="font-bold text-danger">
          {problem}
        </p>
      ) : null}
      {secondsLeft > 0 ? (
        <p className="text-sm text-muted">
          {t("notify.code.newIn", {
            time:
              secondsLeft < 3600
                ? countdownText(secondsLeft, look)
                : waitText(secondsLeft, look),
          })}
        </p>
      ) : (
        <Button
          variant={canType ? "secondary" : "strong"}
          busy={doing === "new"}
          onClick={() => void askForNew()}
        >
          {t("notify.code.new")}
        </Button>
      )}
    </>
  )
}
