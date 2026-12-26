import { Toast } from "@base-ui/react/toast"
import { CircleAlert, CircleCheck, type LucideIcon, X } from "lucide-react"
import { type MouseEvent, type ReactNode, useRef } from "react"
import { useTranslation } from "react-i18next"
import { Amount } from "./amount.tsx"
import { useFocusOnContentAfter } from "./lib/focus.ts"
import type { Flow } from "./lib/format.ts"
import "./toast.css"

const toasts = Toast.createToastManager<MoneyMessage>()

type Message = { tone?: "success" | "danger"; text: string }

/**
 * Says for a few seconds that something worked or didn't, from anywhere in the app. It goes away by
 * itself, so never use it for something a person has to know or do: that belongs on the screen.
 */
export function showToast({ tone = "success", text }: Message) {
  toasts.add({ title: text, type: tone })
}

/** Something that has just happened to somebody's money, while they look at something else. */
export type MoneyMessage = {
  icon: LucideIcon
  /** The money is there. Only then its sign is orange. */
  isHere?: boolean
  /** The other person, by their full name. */
  person: string
  /** What happened. */
  says: string
  /** What came besides, on a line of its own. */
  more?: string
  /** Smaller, at the end of the line: what holds for all money here. */
  note?: string
  amount: number
  flow?: Flow
  /** The page about it. */
  href: string
  /** Opens that page, after a tap anywhere on the message. */
  onOpen: () => void
  /** It has gone away, whoever wanted that. */
  onClose?: () => void
}

/** There is one at a time, and a new one takes its place. */
const MONEY = "money"

/** Long enough to read a name and an amount. Whoever is on it, with a finger or the keyboard, has longer. */
const MONEY_STAYS_MS = 6_000

export function showMoney(money: MoneyMessage) {
  toasts.add({
    id: MONEY,
    type: MONEY,
    data: money,
    timeout: MONEY_STAYS_MS,
    onClose: money.onClose,
  })
}

export const closeMoney = () => {
  toasts.close(MONEY)
}

/** Where the messages appear. Once per app, next to its screens. */
export function Toaster({
  isSaidElsewhere = false,
}: {
  /** The app has a sentence of its own for screen readers. Otherwise they read out what stands in a message, one part after the other. */
  isSaidElsewhere?: boolean
}) {
  const { t } = useTranslation("ui")
  return (
    <Toast.Provider toastManager={toasts} limit={1}>
      <Toast.Portal>
        <Toast.Viewport
          aria-label={t("notifications")}
          aria-live={isSaidElsewhere ? "off" : "polite"}
          data-slot="messages"
        >
          <Messages />
        </Toast.Viewport>
      </Toast.Portal>
    </Toast.Provider>
  )
}

type Shown = Toast.Root.ToastObject<MoneyMessage>

const Messages = () =>
  Toast.useToastManager<MoneyMessage>().toasts.map((toast) =>
    toast.data ? (
      <Money key={toast.id} toast={toast} money={toast.data} />
    ) : (
      <Words key={toast.id} toast={toast} />
    ),
  )

function Words({ toast }: { toast: Shown }) {
  const Icon = toast.type === "danger" ? CircleAlert : CircleCheck
  return (
    <OneMessage toast={toast}>
      <Icon aria-hidden className="size-5 shrink-0" />
      <Toast.Title className="grow py-4 text-base font-bold" />
    </OneMessage>
  )
}

/** A mouse that has moved so far has pulled the message, and not clicked on it. */
const PULLED = 8

function Money({ toast, money }: { toast: Shown; money: MoneyMessage }) {
  const { icon: Icon, isHere, person, says, more, note, amount, flow } = money
  const pressedAt = useRef(0)
  const open = (event: MouseEvent<HTMLElement>) => {
    const isOnButton = (event.target as Element).closest("button") !== null
    // The keyboard clicks without a place.
    const wasPulled =
      event.detail > 0 && Math.abs(event.clientY - pressedAt.current) > PULLED
    if (isOnButton || wasPulled) return
    event.preventDefault() // the link would load the app again
    closeMoney()
    money.onOpen()
  }
  return (
    <OneMessage
      toast={toast}
      onPointerDown={({ clientY }) => {
        pressedAt.current = clientY
      }}
      onClick={open}
    >
      <span
        aria-hidden
        data-slot="money-sign"
        data-is-here={isHere ? "" : undefined}
        className="flex size-11.5 shrink-0 items-center justify-center rounded-tile"
      >
        <Icon className="size-5.5" />
      </span>
      {/* As in a list: where there is no room beside the name, the amount goes below it. */}
      <div className="flex min-w-0 flex-1 flex-wrap items-center gap-x-3 py-2">
        <Toast.Title className="min-w-[4em] flex-1 text-md font-bold">
          <a href={money.href}>
            <bdi>{person}</bdi>
          </a>
        </Toast.Title>
        <span className="ms-auto text-lg font-bold">
          <Amount wraps amount={amount} flow={flow} />
        </span>
        <Toast.Description
          render={<div />}
          className="flex w-full flex-wrap items-baseline gap-x-3 text-sm"
        >
          <span className="grow">{says}</span>
          {note ? <span className="text-xs">{note}</span> : null}
          {more ? <span className="w-full">{more}</span> : null}
        </Toast.Description>
      </div>
    </OneMessage>
  )
}

function OneMessage({
  toast,
  children,
  ...props
}: Toast.Root.Props & { children: ReactNode }) {
  const { t } = useTranslation("ui")
  const root = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(root)
  return (
    <Toast.Root
      ref={root}
      toast={toast}
      swipeDirection="up"
      data-slot="message"
      {...props}
    >
      <Toast.Content className="flex items-center gap-3 ps-4 pe-1">
        {children}
        <Toast.Close
          aria-label={t("close")}
          // By itself it is hidden from screen readers until somebody is on the message, so that nobody hears it read out.
          {...(toast.data && { "aria-hidden": undefined })}
          className="flex size-11 shrink-0 items-center justify-center rounded-tile"
        >
          <X aria-hidden className="size-5" />
        </Toast.Close>
      </Toast.Content>
    </Toast.Root>
  )
}
