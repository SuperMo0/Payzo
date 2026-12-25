import { Button } from "@payzo/ui/button"
import { ConfirmDialog } from "@payzo/ui/confirm-dialog"
import { Switch } from "@payzo/ui/switch"
import { type ReactNode, useState } from "react"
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
import { refusalOf } from "@/shared/api/problem-of"
import { useErrorWords } from "@/shared/error-words"
import { FocusMovesOn } from "@/shared/focus-moves-on"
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
      // It was taken away meanwhile, on another phone. The page shows that.
      if (refusalOf(error) !== "no-email") setProblem(wordsFor(error))
      void askAgain()
    }
    setDoing(undefined)
  }
  const add = (address = "", isTyped = false) => {
    onAdd({ address, isTyped })
  }

  return (
    <div className="flex flex-col gap-4">
      {/* Always in the page, because screen readers only say what appears inside of it. */}
      <p role="status" className="font-bold empty:absolute">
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
      {/* Each has buttons of its own, and the last one that was tapped goes away with its group. */}
      <FocusMovesOn key={newEmail ? "new" : email ? "in use" : "none"}>
        {newEmail ? (
          <>
            {newEmail.code === "refused" || newEmail.code === "notSent" ? (
              <Button
                variant="secondary"
                onClick={() => {
                  add(newEmail.address) // most often it is only a slip
                }}
              >
                {t("notify.receipts.another")}
              </Button>
            ) : null}
            <Button
              variant="secondary"
              busy={doing === "takeBack"}
              onClick={() => void act("takeBack", () => removeNewEmail())}
            >
              {t(email ? "notify.code.takeBackNew" : "notify.code.takeBack")}
            </Button>
          </>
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
      </FocusMovesOn>
    </div>
  )
}

/** On a line of its own, always from left to right, and broken where there is no room. */
const Address = ({ children }: { children: ReactNode }) => (
  <p className="text-md font-bold wrap-anywhere">
    <bdi dir="ltr">{children}</bdi>
  </p>
)
