import { Button } from "@payzo/ui/button"
import { ConfirmDialog } from "@payzo/ui/confirm-dialog"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { Switch } from "@payzo/ui/switch"
import { type ReactNode, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import type {
  EmailResponse,
  NewEmailResponse,
} from "@/shared/api/generated/model"
import {
  removeEmail,
  removeNewEmail,
  switchReceiptsByEmail,
} from "@/shared/api/generated/notifications"
import { useErrorWords } from "@/shared/error-words"
import type { Draft } from "./add-address"
import { ConfirmAddress } from "./confirm-address"
import "./page-words"

type ReceiptsProps = {
  /** Where receipts go. */
  email: EmailResponse | null
  /** What waits for its code. */
  newEmail: NewEmailResponse | null
  /** When the server has said so. */
  asOf: number
  /** Somebody has just added an address, and types the code next. */
  wasAdded: boolean
  askAgain: () => Promise<unknown>
  /** Goes to the steps for an address, with this one to begin with. */
  onAdd: (draft: Draft) => void
}

/** Receipts by email: the address, whether they go there, and the one that waits for its code. */
export function Receipts({
  email,
  newEmail,
  asOf,
  wasAdded,
  askAgain,
  onAdd,
}: ReceiptsProps) {
  const { t } = useTranslation()
  const wordsFor = useErrorWords()
  const part = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(part)
  const [doing, setDoing] = useState<"switch" | "remove" | "takeBack">()
  const [problem, setProblem] = useState<string>()
  /** What has just worked, for whoever listens and for whoever looks. */
  const [news, setNews] = useState<string>()

  const act = async (
    what: NonNullable<typeof doing>,
    work: () => Promise<unknown>,
  ) => {
    setDoing(what)
    setProblem(undefined)
    setNews(undefined)
    try {
      await work()
      await askAgain()
    } catch (error) {
      setProblem(wordsFor(error))
      void askAgain()
    }
    setDoing(undefined)
  }
  const add = (address = "", isTyped = false) => {
    onAdd({ address, isTyped })
  }

  return (
    <div ref={part} className="flex flex-col gap-4">
      {/* Always in the page, because screen readers only say what appears inside of it. */}
      <p role="status" className="font-bold empty:hidden">
        {news}
      </p>
      {email ? (
        <>
          <Address>{email.address}</Address>
          {email.takesMail ? (
            <Switch
              label={t("notify.receipts.switch")}
              detail={t("notify.receipts.switchText")}
              checked={email.getsReceipts}
              busy={doing === "switch"}
              onCheckedChange={(isOn) =>
                void act("switch", () => switchReceiptsByEmail({ isOn }))
              }
            />
          ) : (
            <p className="font-bold">{t("notify.receipts.noMail")}</p>
          )}
        </>
      ) : newEmail ? null : (
        <p>{t("notify.receipts.text")}</p>
      )}
      {newEmail ? (
        <ConfirmAddress
          newEmail={newEmail}
          asOf={asOf}
          withFocus={wasAdded}
          askAgain={askAgain}
          onNews={(news) => {
            setProblem(undefined)
            setNews(news)
          }}
        />
      ) : null}
      {problem ? (
        <p role="alert" className="font-bold text-danger">
          {problem}
        </p>
      ) : null}
      <div className="grid gap-2">
        {newEmail ? (
          <Button
            variant="secondary"
            busy={doing === "takeBack"}
            onClick={() => void act("takeBack", () => removeNewEmail())}
          >
            {t("notify.code.takeBack")}
          </Button>
        ) : email ? (
          <>
            {email.takesMail ? null : (
              <Button
                variant="strong"
                onClick={() => {
                  add(email.address, true)
                }}
              >
                {t("notify.receipts.confirmAgain")}
              </Button>
            )}
            <Button
              variant="secondary"
              onClick={() => {
                add()
              }}
            >
              {t(
                email.takesMail
                  ? "notify.receipts.change"
                  : "notify.receipts.another",
              )}
            </Button>
          </>
        ) : (
          <Button
            variant="secondary"
            onClick={() => {
              add()
            }}
          >
            {t("notify.receipts.add")}
          </Button>
        )}
        {email && !newEmail ? (
          <ConfirmDialog
            destructive
            trigger={
              <Button variant="ghost" busy={doing === "remove"}>
                {t("notify.receipts.remove")}
              </Button>
            }
            title={t("notify.receipts.removeTitle")}
            confirm={t("notify.receipts.remove")}
            onConfirm={() => void act("remove", () => removeEmail())}
          >
            {t("notify.receipts.removeText")}
          </ConfirmDialog>
        ) : null}
      </div>
    </div>
  )
}

/** On a line of its own, always from left to right, and broken where there is no room. */
const Address = ({ children }: { children: ReactNode }) => (
  <p className="text-md font-bold wrap-anywhere">
    <bdi dir="ltr">{children}</bdi>
  </p>
)
