import { Button } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { Field } from "@payzo/ui/field"
import { Form } from "@payzo/ui/form"
import { inDigits, toWesternDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Wordmark } from "@payzo/ui/logo"
import { useQuery, useQueryClient } from "@tanstack/react-query"
import { useLocation } from "@tanstack/react-router"
import { useId, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import * as z from "zod/mini"
import { useAskForCode } from "@/shared/api/generated/sign-in"
import { refusalOf } from "@/shared/api/problem-of"
import { usePageTitle } from "@/shared/page-title"
import { TestMoneyNote } from "@/shared/test-money-note"
import { TopRow } from "@/shared/top-row"
import { useLanguage } from "@/shared/use-language"
import { askWithBotCheck, prepareBotCheck } from "./bot-check"
import { ReceivedCode } from "./received-code"
import { ADULT, signInQuery } from "./steps"
import { needsReceivedCode, useSteps } from "./use-steps"

/** Which numbers are fine is a setting of the server, so it alone decides. */
const Typed = z.object({
  phone: z
    .string()
    .check(z.overwrite(toWesternDigits), z.trim(), z.minLength(1)),
})

/** What only another number can put right, or a change to this one. */
const OF_THE_NUMBER = ["invalid-phone", "number-without-telegram"]

export function PhoneScreen() {
  const { t } = useTranslation()
  usePageTitle(t("signIn.phone.title"))
  const look = useLook()
  const { notice } = useLocation().state
  const { goTo, explain } = useSteps()
  const askForCode = useAskForCode()
  const queryClient = useQueryClient()
  const { data: signIn } = useQuery(signInQuery)
  const [sending, setSending] = useState(false)
  const [wrong, setWrong] = useState<{ phone?: string }>({})
  /** Has nothing to do with the number, so the same one can be sent again. */
  const [problem, setProblem] = useState<string>()
  const [showReceivedCode, setShowReceivedCode] = useState(false)
  /** The number that was sent last. */
  const phone = useRef("")

  const send = async (typed: unknown) => {
    const { data } = Typed.safeParse(typed)
    setProblem(undefined)
    if (!data) {
      setWrong({ phone: t("signIn.phone.missing") })
      return
    }
    phone.current = data.phone
    await ask()
  }

  /** Answers what is wrong with the received code, if that is the problem. */
  const ask = async (receivedCode?: string) => {
    setSending(true)
    setProblem(undefined)
    try {
      const signIn = await askWithBotCheck((botCheck) =>
        askForCode.mutateAsync({
          data: { phone: phone.current, botCheck, receivedCode },
        }),
      )
      await goTo(signIn)
      return undefined
    } catch (error) {
      const words = await explain(error)
      const refusal = refusalOf(error)
      if (refusal === "wrong-received-code") return words
      if (OF_THE_NUMBER.includes(refusal ?? "")) setWrong({ phone: words })
      else setProblem(words)
      setShowReceivedCode(needsReceivedCode(error))
      return undefined
    } finally {
      setSending(false)
    }
  }

  const noticeId = useId()
  const textId = useId()

  return (
    <>
      <BrandRow />
      {notice ? (
        <p id={noticeId} role="status" className="mb-4 rounded-panel panel p-5">
          {t(`signIn.notice.${notice}`)}
        </p>
      ) : null}
      <div className="mb-4 px-2">
        <h1 className="text-2xl">{t("signIn.phone.title")}</h1>
        <p id={textId} className="mt-2 text-muted">
          {t(
            signIn?.channels.includes("sms")
              ? "signIn.phone.textWithSms"
              : "signIn.phone.text",
          )}
        </p>
      </div>
      <Form errors={wrong} onFormSubmit={(typed) => void send(typed)}>
        <Card className="p-4">
          <Field
            label={t("signIn.phone.label")}
            hint={t("signIn.phone.hint", { start: inDigits("09", look) })}
            error={wrong.phone}
            aria-describedby={notice ? `${noticeId} ${textId}` : textId}
            leftToRight
            className="text-typed font-bold"
            type="tel"
            autoComplete="tel"
            enterKeyHint="send"
            required
            data-autofocus
            name="phone"
            // Whoever comes back to correct the number finds it here.
            defaultValue={
              queryClient.getQueryData(signInQuery.queryKey)?.phone ?? ""
            }
            onChange={() => {
              prepareBotCheck()
              setWrong({})
              setProblem(undefined)
              setShowReceivedCode(false)
            }}
          />
        </Card>
        {problem ? (
          <p role="alert" className="px-2 font-bold text-danger">
            {problem}
          </p>
        ) : null}
        <Button type="submit" wide busy={sending}>
          {t("signIn.phone.send")}
        </Button>
      </Form>
      {showReceivedCode ? <ReceivedCode onSend={ask} /> : null}
      <div className="mt-auto flex flex-col items-center gap-3 px-5 pt-8 pb-2 text-center text-sm text-muted">
        <p>{t("signIn.about", { age: inDigits(ADULT, look) })}</p>
        <TestMoneyNote />
      </div>
    </>
  )
}

/** Somebody who can't read Arabic finds their language on the first screen. */
function BrandRow() {
  const { t } = useTranslation()
  const { shownLanguage, changeLanguage, failed } = useLanguage()
  const other = shownLanguage === "ar" ? "en" : "ar"
  return (
    <>
      <TopRow
        end={
          <Button
            variant="secondary"
            className="bg-surface"
            onClick={() => {
              changeLanguage(other)
            }}
          >
            <span lang={other}>{other === "en" ? "English" : "العربية"}</span>
          </Button>
        }
      >
        <Wordmark className="h-8" />
      </TopRow>
      {failed ? (
        <p role="alert" className="mt-2 text-sm text-danger">
          {t("me.languageFailed")}
        </p>
      ) : null}
    </>
  )
}
