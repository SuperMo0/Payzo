import { Button } from "@payzo/ui/button"
import { CodeField } from "@payzo/ui/code-field"
import { Form } from "@payzo/ui/form"
import { addressText, formatPhone, inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useQuery } from "@tanstack/react-query"
import { useId, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import * as z from "zod/mini"
import { useCheckCode } from "@/shared/api/generated/sign-in"
import { refusalOf } from "@/shared/api/problem-of"
import { BackLink } from "@/shared/back-link"
import { usePageTitle } from "@/shared/page-title"
import { NewCode } from "./new-code"
import { signInQuery } from "./steps"
import { useSteps } from "./use-steps"

const Typed = z.object({ code: z.string().check(z.length(6)) })

export function CodeScreen() {
  const { t } = useTranslation()
  usePageTitle(t("signIn.code.title"))
  const look = useLook()
  const { data: signIn } = useQuery(signInQuery)
  const { goTo, explain } = useSteps()
  const checkCode = useCheckCode()
  const field = useRef<HTMLInputElement>(null)
  const [code, setCode] = useState("")
  const [sending, setSending] = useState(false)
  const [wrong, setWrong] = useState<{ code?: string }>({})
  /** Has nothing to do with the code, so the same one can be sent again. */
  const [problem, setProblem] = useState<string>()
  const titleId = useId()
  const textId = useId()
  const warningId = useId()

  const type = (code: string) => {
    setCode(code)
    setWrong({})
  }

  const send = async (code: string) => {
    const { data } = Typed.safeParse({ code })
    setProblem(undefined)
    if (!data) {
      setWrong({ code: t("signIn.code.incomplete") })
      return
    }
    setSending(true)
    try {
      await goTo(await checkCode.mutateAsync({ data }))
    } catch (error) {
      const words = await explain(error)
      if (refusalOf(error)) {
        setCode("") // it is worth nothing now
        setWrong({ code: words })
      } else setProblem(words)
    }
    setSending(false)
  }

  return (
    <>
      <BackLink to="/sign-in" />
      <h1 id={titleId} className="text-xl">
        {t("signIn.code.title")}
      </h1>
      <p id={textId} className="mt-2 text-muted">
        {t("signIn.code.sentTo", {
          length: inDigits("6", look),
          phone: formatPhone(signIn?.phone ?? "", look),
        })}{" "}
        {t(`signIn.code.where.${signIn?.channel ?? "telegram"}`)}
      </p>
      {/* Telegram writes its message itself, so this is the only place to say it. */}
      <p id={warningId} className="mt-2 text-sm">
        {t("signIn.code.warning", { address: addressText() })}
      </p>
      <Form
        className="mt-6"
        aria-labelledby={titleId}
        errors={wrong}
        onFormSubmit={() => void send(code)}
      >
        <CodeField
          autoFocus
          aria-describedby={`${textId} ${warningId}`}
          label={t("signIn.code.label")}
          error={wrong.code}
          readOnly={sending}
          ref={field}
          value={code}
          onValueChange={type}
          onComplete={(code) => void send(code)}
        />
        {problem ? (
          <p role="alert" className="text-danger">
            {problem}
          </p>
        ) : null}
        <Button type="submit" wide busy={sending}>
          {t("signIn.code.check")}
        </Button>
      </Form>
      <NewCode
        onSent={() => {
          type("")
          field.current?.focus()
        }}
      />
    </>
  )
}
