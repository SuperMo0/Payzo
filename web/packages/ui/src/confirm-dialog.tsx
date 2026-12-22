import { AlertDialog } from "@base-ui/react/alert-dialog"
import { type ReactElement, type ReactNode, useRef } from "react"
import { useTranslation } from "react-i18next"
import { Button } from "./button.tsx"

type ConfirmDialogProps = {
  /** The button that opens it. Leave it out to open the dialog with `open`. */
  trigger?: ReactElement
  open?: boolean
  onOpenChange?: (open: boolean) => void
  /** The question, such as "Sign out of this phone?" */
  title: string
  /** What happens then. */
  children: ReactNode
  /** The answer that goes ahead, in the words of the question: "Sign out", never "OK". */
  confirm: string
  onConfirm: () => void
  /** It can't be undone. */
  destructive?: boolean
}

/** Asks one question and waits for the answer. A tap outside doesn't count as one. */
export function ConfirmDialog({
  trigger,
  title,
  children,
  confirm,
  onConfirm,
  destructive = false,
  ...state
}: ConfirmDialogProps) {
  const { t } = useTranslation("ui")
  const cancelButton = useRef<HTMLButtonElement>(null)
  return (
    <AlertDialog.Root {...state}>
      {trigger ? <AlertDialog.Trigger render={trigger} /> : null}
      <AlertDialog.Portal>
        <AlertDialog.Backdrop className="fixed inset-0 min-h-dvh bg-scrim transition-opacity duration-quick data-ending-style:opacity-0 data-starting-style:opacity-0" />
        <AlertDialog.Viewport className="fixed inset-0 flex items-center justify-center p-6">
          <AlertDialog.Popup
            // Enter, pressed too soon, must not do something that can't be undone.
            initialFocus={destructive ? cancelButton : undefined}
            className="max-h-full w-full max-w-sm overflow-y-auto rounded-lg panel p-6 text-center shadow-floating transition-[scale,opacity] duration-quick data-ending-style:opacity-0 data-starting-style:scale-95 data-starting-style:opacity-0"
          >
            <AlertDialog.Title className="text-lg">{title}</AlertDialog.Title>
            <AlertDialog.Description className="mt-2 text-muted">
              {children}
            </AlertDialog.Description>
            <div className="mt-6 flex flex-col gap-2">
              <AlertDialog.Close
                render={
                  <Button
                    wide
                    variant={destructive ? "destructive" : "primary"}
                  />
                }
                onClick={onConfirm}
              >
                {confirm}
              </AlertDialog.Close>
              <AlertDialog.Close
                ref={cancelButton}
                render={<Button wide variant="secondary" />}
              >
                {t("cancel")}
              </AlertDialog.Close>
            </div>
          </AlertDialog.Popup>
        </AlertDialog.Viewport>
      </AlertDialog.Portal>
    </AlertDialog.Root>
  )
}
