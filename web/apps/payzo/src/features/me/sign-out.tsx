import { Button } from "@payzo/ui/button"
import { ConfirmDialog } from "@payzo/ui/confirm-dialog"
import { useMutation } from "@tanstack/react-query"
import { useTranslation } from "react-i18next"
import { problemOf } from "@/shared/api/problem-of"
import { signOut } from "@/shared/api/session"
import { recordError } from "@/shared/telemetry/record-error"
import "./me-words"

export function SignOut() {
  const { t } = useTranslation()
  // When it works, the sign-in takes the place of this screen.
  const { mutate, isPending, isSuccess, error } = useMutation({
    mutationFn: signOut,
    onError: (error) => {
      recordError(error)
    },
  })

  return (
    <div>
      <ConfirmDialog
        destructive
        trigger={
          <Button wide variant="secondary" busy={isPending || isSuccess}>
            {t("me.signOut.button")}
          </Button>
        }
        title={t("me.signOut.title")}
        confirm={t("me.signOut.button")}
        onConfirm={() => {
          mutate()
        }}
      >
        {t("me.signOut.text")}
      </ConfirmDialog>
      {error ? (
        <p
          role="alert"
          className="mt-2 text-center text-sm font-bold text-danger"
        >
          {t("me.signOut.failed")}{" "}
          {t(`error.${problemOf(error)}.whatToDo`, { ns: "ui" })}
        </p>
      ) : null}
    </div>
  )
}
