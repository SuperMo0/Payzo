import { Button } from "@payzo/ui/button"
import { useMutation } from "@tanstack/react-query"
import { lazy, Suspense, useEffect, useState } from "react"
import { useTranslation } from "react-i18next"
import { problemOf } from "@/shared/api/problem-of"
import { signOut } from "@/shared/api/session"
import { forgetWhoWasHere } from "@/shared/notifications/subscription"
import { isMissingFile } from "@/shared/releases/missing-file"
import { recordError } from "@/shared/telemetry/record-error"
import "./me-words"

/** The code of dialogs is the largest part of Me, and nobody can sign out without a connection. So the phone doesn't keep it. */
const loadDialog = () => import("@payzo/ui/confirm-dialog")
const ConfirmDialog = lazy(async () => ({
  default: (await loadDialog()).ConfirmDialog,
}))

export function SignOut() {
  const { t } = useTranslation()
  const [asks, setAsks] = useState(false)
  const ask = useMutation({
    mutationFn: async () => {
      await loadDialog()
      setAsks(true)
    },
    onError: (error) => {
      recordError(error)
    },
  })
  // When it works, the sign-in takes the place of this screen.
  const leave = useMutation({
    mutationFn: async () => {
      await signOut()
      // The server has stopped already. Nobody waits for the browser.
      void forgetWhoWasHere()
    },
    onError: (error) => {
      recordError(error)
    },
  })
  const error = ask.error ?? leave.error
  useEffect(() => {
    // Ready before the tap. If it doesn't arrive, it is asked for again then.
    loadDialog().catch(() => undefined)
  }, [])

  return (
    <div>
      <Button
        wide
        variant="secondary"
        aria-haspopup="dialog"
        busy={ask.isPending || leave.isPending || leave.isSuccess}
        onClick={() => {
          ask.mutate()
        }}
      >
        {t("me.signOut.button")}
      </Button>
      {ask.isSuccess ? (
        <Suspense>
          <ConfirmDialog
            open={asks}
            onOpenChange={setAsks}
            destructive
            title={t("me.signOut.title")}
            confirm={t("me.signOut.button")}
            onConfirm={() => {
              leave.mutate()
            }}
          >
            {t("me.signOut.text")}
          </ConfirmDialog>
        </Suspense>
      ) : null}
      {error ? (
        <p
          role="alert"
          className="mt-2 text-center text-sm font-bold text-danger"
        >
          {t("me.signOut.failed")}{" "}
          {t(
            `error.${isMissingFile(error) ? "unreachable" : problemOf(error)}.whatToDo`,
            { ns: "ui" },
          )}
        </p>
      ) : null}
    </div>
  )
}
