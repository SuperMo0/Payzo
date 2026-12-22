import { zodResolver } from "@hookform/resolvers/zod"
import { Button } from "@payzo/ui/button"
import { CodeField } from "@payzo/ui/code-field"
import { formatPhone, inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useQuery } from "@tanstack/react-query"
import { useId } from "react"
import { useController, useForm } from "react-hook-form"
import { useTranslation } from "react-i18next"
import * as z from "zod/mini"
import { useCheckCode } from "@/shared/api/generated/payzo"
import { refusalOf } from "@/shared/api/problem-of"
import { BackLink } from "@/shared/back-link"
import { usePageTitle } from "@/shared/page-title"
import { NewCode } from "./new-code"
import { signInQuery } from "./steps"
import { useSteps } from "./use-steps"

const Form = z.object({ code: z.string().check(z.length(6)) })

export function CodeScreen() {
  const { t } = useTranslation()
  usePageTitle(t("signIn.code.title"))
  const look = useLook()
  const { data: signIn } = useQuery(signInQuery)
  const { goTo, explain } = useSteps()
  const checkCode = useCheckCode()
  const { control, handleSubmit, setError, clearErrors, setFocus, resetField } =
    useForm({
      resolver: zodResolver(Form),
      // Not while somebody is still typing.
      reValidateMode: "onSubmit",
      defaultValues: { code: "" },
    })
  const {
    field: { ref, value, onChange },
    fieldState: { error },
  } = useController({ control, name: "code" })

  const textId = useId()

  const submit = handleSubmit(async (data) => {
    try {
      await goTo(await checkCode.mutateAsync({ data }))
    } catch (error) {
      const message = await explain(error)
      if (!message) return
      // A refused code is worth nothing. One that got no answer can be sent again.
      if (refusalOf(error)) resetField("code")
      setError("code", { type: "server", message }, { shouldFocus: true })
    }
  })

  return (
    <>
      <BackLink to="/sign-in" />
      <h1 className="text-xl">{t("signIn.code.title")}</h1>
      <p id={textId} className="mt-2 text-muted">
        {t("signIn.code.sentTo", {
          length: inDigits("6", look),
          phone: formatPhone(signIn?.phone ?? "", look),
        })}
      </p>
      <form
        noValidate
        className="mt-6 flex flex-col gap-4"
        onSubmit={(event) => void submit(event)}
      >
        <CodeField
          autoFocus
          aria-describedby={textId}
          label={t("signIn.code.label")}
          error={
            error?.type === "server"
              ? error.message
              : error && t("signIn.code.incomplete")
          }
          readOnly={checkCode.isPending}
          ref={ref}
          value={value}
          onValueChange={(code) => {
            clearErrors("code")
            onChange(code)
          }}
          onComplete={() => void submit()}
        />
        <Button type="submit" wide busy={checkCode.isPending}>
          {t("signIn.code.check")}
        </Button>
      </form>
      <NewCode
        onSent={() => {
          resetField("code")
          setFocus("code")
        }}
      />
    </>
  )
}
