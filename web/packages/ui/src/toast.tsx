import { Toast } from "@base-ui/react/toast"
import { CircleAlert, CircleCheck, X } from "lucide-react"
import { useTranslation } from "react-i18next"

const toasts = Toast.createToastManager()

type Message = { tone?: "success" | "danger"; text: string }

/**
 * Says for a few seconds that something worked or didn't, from anywhere in the app. It goes away by
 * itself, so never use it for something a person has to know or do: that belongs on the screen.
 */
export function showToast({ tone = "success", text }: Message) {
  toasts.add({ title: text, type: tone })
}

/** Where the messages appear. Once per app, next to its screens. */
export function Toaster() {
  const { t } = useTranslation("ui")
  return (
    <Toast.Provider toastManager={toasts} limit={1}>
      <Toast.Portal>
        <Toast.Viewport
          aria-label={t("notifications")}
          className="fixed inset-x-2 top-[calc(--spacing(2)+env(safe-area-inset-top))] z-1 mx-auto max-w-sm outline-none"
        >
          <Messages />
        </Toast.Viewport>
      </Toast.Portal>
    </Toast.Provider>
  )
}

function Messages() {
  const { t } = useTranslation("ui")
  const { toasts } = Toast.useToastManager()
  return toasts.map((toast) => {
    const Icon = toast.type === "danger" ? CircleAlert : CircleCheck
    return (
      <Toast.Root
        key={toast.id}
        toast={toast}
        swipeDirection="up"
        className="absolute inset-x-0 top-0 translate-y-(--toast-swipe-movement-y) rounded-bar border border-transparent bg-strong text-on-strong shadow-floating transition-[translate,opacity] duration-smooth select-none data-ending-style:-translate-y-full data-ending-style:opacity-0 data-limited:opacity-0 data-starting-style:-translate-y-full data-starting-style:opacity-0"
      >
        <Toast.Content className="flex items-center gap-3 ps-4 pe-1">
          <Icon aria-hidden className="size-5 shrink-0" />
          <Toast.Title className="grow py-4 text-base font-bold" />
          <Toast.Close
            aria-label={t("close")}
            className="flex size-11 shrink-0 items-center justify-center rounded-tile outline-on-strong"
          >
            <X aria-hidden className="size-5" />
          </Toast.Close>
        </Toast.Content>
      </Toast.Root>
    )
  })
}
