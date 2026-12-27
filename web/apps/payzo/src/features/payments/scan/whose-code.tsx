import { Button, buttonStyle } from "@payzo/ui/button"
import { waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { WaitingDots } from "@payzo/ui/loading"
import { useQuery } from "@tanstack/react-query"
import { Link, useNavigate } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { scanCode } from "@/shared/api/generated/recipients"
import { problemOf, refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { FocusMovesOn } from "@/shared/focus-moves-on"
import { Answer } from "../answer"
import { nameComes } from "../movement"
import { usePaying } from "../paying"

/** What the server says about a code that it can't pay. Asking again about the same one wouldn't help. */
const REFUSALS = [
  "not-a-payzo-code",
  "damaged-code",
  "unknown-code",
  "own-code",
  "cannot-receive",
] as const

/** Only when it is new here. */
const comes = (name: HTMLElement | null) => {
  nameComes(name)
}

/**
 * The full name of the person who gets the money, before anything else. A false code can lie over the right one (ABUSE-4), and then this is
 * where somebody notices.
 */
export function WhoseCode({
  code,
  onAgain,
}: {
  code: string
  onAgain: () => void
}) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const { setDraft } = usePaying()
  const found = useQuery({
    queryKey: ["scanned", code],
    queryFn: ({ signal }) => scanCode({ code }, { signal }),
    staleTime: Infinity,
    gcTime: 0, // it is somebody else's name
    retry: false,
  })
  const name = found.data?.name
  const refusal = found.error ? refusalOf(found.error) : undefined
  const isUnexpected =
    !!found.error &&
    refusal !== "too-many-qr-codes" &&
    refusal !== "no-linked-account" &&
    !REFUSALS.some((one) => one === refusal)

  const again = (
    <Button
      wide
      variant={name || isUnexpected ? "secondary" : "primary"}
      onClick={onAgain}
    >
      {t("scan.another")}
    </Button>
  )
  return (
    <>
      <div
        data-part="panel"
        role="status"
        className="flex grow flex-col items-center justify-center rounded-panel panel p-5 text-center"
      >
        {name ? (
          <Answer
            title={
              <bdi ref={comes} className="inline-block">
                {name}
              </bdi>
            }
            large
          >
            {t("pay.find.isThis")}
          </Answer>
        ) : found.error ? (
          <Refused error={found.error} />
        ) : (
          <>
            <p className="mb-4 text-muted">{t("scan.whose")}</p>
            <span aria-hidden>
              <WaitingDots />
            </span>
          </>
        )}
      </div>
      <FocusMovesOn className="mt-2 grid gap-2">
        {name ? (
          <>
            <Button
              wide
              onClick={() => {
                setDraft({ person: { name, code }, typed: "", note: "" })
                void navigate({ to: "/pay/amount" })
              }}
            >
              {t("pay.next")}
            </Button>
            {again}
          </>
        ) : refusal === "no-linked-account" ? (
          <Link to="/link" className={buttonStyle({ wide: true })}>
            {t("home.link.button")}
          </Link>
        ) : isUnexpected ? (
          <>
            <Button
              wide
              busy={found.isFetching}
              onClick={() => void found.refetch()}
            >
              {t(found.isFetching ? "error.retrying" : "error.retry", {
                ns: "ui",
              })}
            </Button>
            {again}
          </>
        ) : found.error ? (
          <>
            {refusal === "too-many-qr-codes" ? null : again}
            <Link
              to="/pay/phone"
              className={buttonStyle({ variant: "secondary", wide: true })}
            >
              {t("scan.byPhone")}
            </Link>
          </>
        ) : null}
      </FocusMovesOn>
    </>
  )
}

/** Nobody to pay there, and why. */
function Refused({ error }: { error: Error }) {
  const { t } = useTranslation()
  const look = useLook()
  const refusal = refusalOf(error)
  const known = REFUSALS.find((one) => one === refusal)
  if (known)
    return (
      <Answer title={t(`scan.refused.${known}.title`)}>
        {t(`scan.refused.${known}.text`)}
      </Answer>
    )
  switch (refusal) {
    case "too-many-qr-codes": {
      const seconds =
        error instanceof ServerError ? error.retryAfterSeconds : undefined
      return (
        <Answer title={t("scan.refused.tooMany.title")}>
          {t("scan.refused.tooMany.text", {
            wait: waitText(seconds ?? 3600, look),
          })}
        </Answer>
      )
    }
    case "no-linked-account":
      return <Answer title={t("needsBank.title")}>{t("needsBank.text")}</Answer>
    default: {
      const problem = problemOf(error)
      return (
        <Answer title={t(`error.${problem}.title`, { ns: "ui" })}>
          {t(`error.${problem}.whatToDo`, { ns: "ui" })}
        </Answer>
      )
    }
  }
}
