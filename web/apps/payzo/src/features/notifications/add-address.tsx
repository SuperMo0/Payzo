import { Button } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { Field } from "@payzo/ui/field"
import { Form } from "@payzo/ui/form"
import { addressText, toWesternDigits, waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useEffect, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import * as z from "zod/mini"
import type { NotificationsResponse } from "@/shared/api/generated/model"
import { addEmail, getEmailOptions } from "@/shared/api/generated/notifications"
import { refusalOf } from "@/shared/api/problem-of"
import { ServerError, UnreachableError } from "@/shared/api/send"
import { useLock } from "@/shared/api/session"
import { usePageTitle } from "@/shared/page-title"
import { ProofPad } from "@/shared/proof/proof-pad"
import { Question } from "@/shared/screen"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/customer-words"
import "./page-words"

/** What somebody has typed so far. */
export type Draft = {
  address: string
  /** They have typed it, and approve it next. */
  isTyped?: boolean
}

/** Only a slip that everybody sees. What counts as an address the server knows (`EmailAddress.cs`), before it looks at the PIN. */
const Typed = z.object({
  address: z.string().check(z.regex(/^[^\s@]+@[^\s@]+\.[^\s@]+$/)),
})

/** An Arabic keyboard has digits of its own, and phones leave a space behind an address that they fill in. */
const tidy = (address: string) => toWesternDigits(address).trim()

type AddAddressProps = {
  draft: Draft
  /** The address where receipts go until the new one is confirmed. */
  now?: string
  /** Asks the server how things stand, after an answer that got lost. */
  askAgain: () => Promise<NotificationsResponse | undefined>
  /** The server has it, and sends a code there. */
  onAdded: () => void
  /** Back to the page, with nothing changed. */
  onLeave: () => void
}

/** Somebody types an email address, and approves it with Face ID or the PIN. */
export function AddAddress({
  draft,
  now,
  askAgain,
  onAdded,
  onLeave,
}: AddAddressProps) {
  const { t } = useTranslation()
  const look = useLook()
  usePageTitle(t("notify.address.title"))
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  const [address, setAddress] = useState(draft.address)
  const [isTyped, setTyped] = useState(draft.isTyped ?? false)
  const [wrong, setWrong] = useState<{ address?: string }>({})
  /** Has nothing to do with the address, so the same one can be sent again. */
  const [problem, setProblem] = useState<string>()

  const invalidText = t("notify.address.invalid", {
    example: addressText("name@mail.com"),
  })

  /** The two refusals that Face ID or a PIN can't help with bring people back to the address. */
  const goBack = (error: unknown) => {
    const refusal = refusalOf(error)
    if (refusal === "invalid-email") setWrong({ address: invalidText })
    else if (refusal === "too-many-email-codes") {
      const seconds =
        error instanceof ServerError ? error.retryAfterSeconds : undefined
      setProblem(
        t("notify.address.tooMany", { wait: waitText(seconds ?? 60, look) }),
      )
    } else throw error
    setTyped(false)
  }

  if (isTyped) {
    const what = t("notify.address.approve", { address: addressText(address) })
    return (
      <>
        <TopRow back="/me" />
        <ProofPad
          title={what}
          passkeyLabel={t("proof.passkey")}
          pinTitle={t("proof.pin")}
          hint={hasPasskey ? undefined : what}
          askForPasskey={async () => {
            try {
              return await getEmailOptions({ address })
            } catch (error) {
              goBack(error)
              return undefined
            }
          }}
          onProof={async (proof) => {
            try {
              await addEmail({ address, ...proof })
            } catch (error) {
              // The answer can have got lost. For the first seconds every code is on its way, so this one is ours.
              const isThere =
                error instanceof UnreachableError &&
                (await askAgain())?.newEmail?.code === "onItsWay"
              if (!isThere) {
                goBack(error)
                return
              }
            }
            await askAgain()
            onAdded()
          }}
        />
      </>
    )
  }
  return (
    <Question
      back="/me"
      title={t("notify.address.title")}
      text={
        <>
          <p>{t("notify.address.text")}</p>
          {now ? (
            <p className="mt-2 wrap-anywhere">
              {t("notify.address.stays", { address: addressText(now) })}
            </p>
          ) : null}
        </>
      }
    >
      <Form
        errors={wrong}
        onFormSubmit={() => {
          setProblem(undefined)
          const { data } = Typed.safeParse({ address: tidy(address) })
          if (!data) {
            setWrong({
              address: tidy(address)
                ? invalidText
                : t("notify.address.missing"),
            })
            return
          }
          setAddress(data.address)
          setTyped(true)
        }}
      >
        <Card className="p-4">
          <AddressField
            value={address}
            error={wrong.address}
            onValueChange={(address) => {
              setAddress(address)
              setWrong({})
            }}
          />
        </Card>
        {problem ? (
          <p role="alert" className="px-2 font-bold text-danger">
            {problem}
          </p>
        ) : null}
        <div className="grid gap-2">
          <Button type="submit" wide>
            {t("notify.address.next")}
          </Button>
          <Button wide variant="secondary" onClick={onLeave}>
            {t("notify.address.leave")}
          </Button>
        </div>
      </Form>
    </Question>
  )
}

function AddressField({
  value,
  error,
  onValueChange,
}: {
  value: string
  error?: string
  onValueChange: (address: string) => void
}) {
  const { t } = useTranslation()
  const field = useRef<HTMLInputElement>(null)
  // It takes the place of another screen, so people start here.
  useEffect(() => {
    field.current?.focus({ preventScroll: true })
  }, [])
  return (
    <Field
      ref={field}
      label={t("notify.address.label")}
      error={error}
      name="address"
      // Not `email`: the browser would then judge too, in words of its own, and it rewrites addresses in other letters.
      type="text"
      inputMode="email"
      autoComplete="email"
      autoCapitalize="none"
      autoCorrect="off"
      spellCheck={false}
      enterKeyHint="next"
      required
      leftToRight
      value={value}
      onChange={(event) => {
        onValueChange(event.currentTarget.value)
      }}
    />
  )
}
