import { zodResolver } from "@hookform/resolvers/zod"
import { Button } from "@payzo/ui/button"
import { Field } from "@payzo/ui/field"
import { inDigits, toWesternDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useQueryClient } from "@tanstack/react-query"
import { useLocation } from "@tanstack/react-router"
import { useId } from "react"
import { useForm } from "react-hook-form"
import { useTranslation } from "react-i18next"
import * as z from "zod/mini"
import { useAskForCode } from "@/shared/api/generated/payzo"
import { usePageTitle } from "@/shared/page-title"
import { useLanguage } from "@/shared/use-language"
import { ADULT, signInQuery } from "./steps"
import { useSteps } from "./use-steps"

/** Which numbers are fine is a setting of the server, so it alone decides. */
const Form = z.object({
  phone: z
    .string()
    .check(z.overwrite(toWesternDigits), z.trim(), z.minLength(1)),
})

export function PhoneScreen() {
  const { t } = useTranslation()
  usePageTitle(t("signIn.phone.title"))
  const look = useLook()
  const { notice } = useLocation().state
  const { goTo, explain } = useSteps()
  const askForCode = useAskForCode()
  const queryClient = useQueryClient()
  const { register, handleSubmit, setError, formState } = useForm({
    resolver: zodResolver(Form),
    // Whoever comes back to correct the number finds it here.
    defaultValues: {
      phone: queryClient.getQueryData(signInQuery.queryKey)?.phone ?? "",
    },
  })

  const submit = handleSubmit(async (data) => {
    try {
      await goTo(await askForCode.mutateAsync({ data }))
    } catch (error) {
      const message = await explain(error)
      setError("phone", { type: "server", message }, { shouldFocus: true })
    }
  })
  const { phone: error } = formState.errors
  const noticeId = useId()
  const textId = useId()

  return (
    <>
      <BrandRow />
      <p className="mt-2 text-sm text-muted">
        {t("signIn.about", { age: inDigits(ADULT, look) })}
      </p>
      {notice ? (
        <p
          id={noticeId}
          role="status"
          className="mt-6 rounded-md bg-surface p-4"
        >
          {t(`signIn.notice.${notice}`)}
        </p>
      ) : null}
      <h1 className="mt-8 text-xl">{t("signIn.phone.title")}</h1>
      <p id={textId} className="mt-2 text-muted">
        {t("signIn.phone.text")}
      </p>
      <form
        noValidate
        className="mt-6 flex flex-col gap-4"
        onSubmit={(event) => void submit(event)}
      >
        <Field
          label={t("signIn.phone.label")}
          hint={t("signIn.phone.hint", { start: inDigits("09", look) })}
          error={
            error?.type === "server"
              ? error.message
              : error && t("signIn.phone.missing")
          }
          aria-describedby={notice ? `${noticeId} ${textId}` : textId}
          leftToRight
          type="tel"
          autoComplete="tel"
          enterKeyHint="send"
          required
          data-autofocus
          {...register("phone")}
        />
        <Button type="submit" wide busy={formState.isSubmitting}>
          {t("signIn.phone.send")}
        </Button>
      </form>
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
      <div className="flex items-center justify-between gap-4">
        <p className="font-heading text-lg font-semibold text-brand-text">
          {t("appName")}
        </p>
        <Button
          variant="ghost"
          lang={other}
          className="-me-6"
          onClick={() => {
            changeLanguage(other)
          }}
        >
          {other === "en" ? "English" : "العربية"}
        </Button>
      </div>
      {failed ? (
        <p role="alert" className="mt-2 text-sm text-danger">
          {t("me.languageFailed")}
        </p>
      ) : null}
    </>
  )
}
