import { Button, buttonStyle } from "@payzo/ui/button"
import { Keypad } from "@payzo/ui/keypad"
import { inDigits, waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { digitsIn, readPhone, typedPhoneText } from "@payzo/ui/lib/typed-phone"
import { WaitingDots } from "@payzo/ui/loading"
import { useQuery } from "@tanstack/react-query"
import { Link, useNavigate } from "@tanstack/react-router"
import { ClipboardPaste, Share } from "lucide-react"
import { type ReactNode, useId, useLayoutEffect, useState } from "react"
import { useTranslation } from "react-i18next"
import { findRecipient } from "@/shared/api/generated/recipients"
import { problemOf, recordProblem, refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/customer-words"
import { growPanel } from "./list-movement"
import { nameComes } from "./movement"
import { usePaying } from "./paying"
import "./pay-words"

/** Only when it is new here. */
const comes = (name: HTMLElement | null) => {
  if (name) nameComes(name.parentElement)
}

/** The server has looked, and there is nobody to pay. Asking again wouldn't help. */
const NOBODY = ["not-on-payzo", "own-number", "invalid-phone"]

/** How a mobile number in Syria begins. */
const START = "09"

/** No phone number in the world is longer: 00, and up to 15 digits (E.164). */
const LONGEST = 17

/** Finds somebody by their phone number. The full name is what counts: it takes the most room there is. */
export function FindScreen() {
  const { t } = useTranslation()
  usePageTitle(t("pay.whom.title"))
  const look = useLook()
  const navigate = useNavigate()
  const { phone, setPhone, setDraft } = usePaying()
  /** What a press on the button said that came too early, or what became of pasting. */
  const [said, setSaid] = useState<string>()
  const statusId = useId()

  useLayoutEffect(() => {
    growPanel(document.querySelector("main [data-slot=panel]"))
  }, [])

  // All the digits decide, and nobody is looked up before they are a whole number: a part of it can be a stranger's.
  const { whole, missing, fault } = readPhone(phone)
  // Asking about the same number again costs nothing, so this may repeat by itself. The answer stays in memory only.
  const found = useQuery({
    queryKey: ["recipient", whole],
    queryFn: ({ signal }) => findRecipient({ phone: whole! }, { signal }),
    enabled: !!whole,
    staleTime: Infinity,
    retry: false,
  })
  const answer = whole ? found : undefined
  const name = answer?.data?.name
  const refusal = answer?.error ? refusalOf(answer.error) : undefined

  const type = (text: string) => {
    const typed = digitsIn(text)
    // Somebody has pasted something else, such as the number of an account or two numbers. Every digit that was typed stays.
    const isNone =
      (!typed && !!text.trim()) ||
      (typed.length > LONGEST && typed.length > phone.length + 1)
    setSaid(isNone ? t("pay.find.invalidText") : undefined)
    setPhone(isNone ? "" : typed)
  }
  const paste = async () => {
    try {
      type(await navigator.clipboard.readText())
    } catch {
      setSaid(t("pay.find.pasteFailed")) // they said no, or this browser never lets a page read it
    }
  }
  const start = inDigits(START, look)
  const count = Math.abs(missing)
  const number = inDigits(String(count), look)
  /** 963 is always the country's code. Whoever means a number such as 0963 123 456 finds out here what to do. */
  const needsZero =
    missing > 0 && phone.startsWith("963")
      ? ` ${t("refused.needs-zero", { start: inDigits("0963", look) })}`
      : ""
  /** More digits don't make it right, so it is said at once. */
  const whatIsWrong =
    fault === "foreign"
      ? t("pay.find.invalidText")
      : fault === "start"
        ? t("pay.find.start", { start }) + needsZero
        : missing < 0
          ? `${t("pay.find.tooLong", { count, number })} ${t("pay.find.invalidText")}`
          : undefined

  return (
    <>
      <TopRow back="/pay" />
      <Keypad
        autoFocus
        label={t("pay.find.label")}
        describedBy={statusId}
        onKey={(key) => {
          type(key === "delete" ? phone.slice(0, -1) : phone + key)
        }}
        extraKey={{
          icon: ClipboardPaste,
          label: t("pay.find.paste"),
          onPress: () => void paste(),
        }}
      >
        <h1 className="sr-only">{t("pay.whom.title")}</h1>
        <PhoneInput
          phone={phone}
          onType={type}
          hasAnswer={!!whole}
          isWrong={!!whatIsWrong}
          describedBy={statusId}
        />
        <div
          id={statusId}
          role="status"
          className="flex min-h-26 w-full flex-col items-center"
        >
          {name ? (
            <Answer title={<bdi ref={comes}>{name}</bdi>} large>
              {t("pay.find.isThis")}
            </Answer>
          ) : answer?.error ? (
            <NotFound error={answer.error} />
          ) : answer ? (
            <>
              <p className="mb-4 text-muted">{t("pay.find.searching")}</p>
              <span aria-hidden>
                <WaitingDots />
              </span>
            </>
          ) : (
            <p
              className={
                whatIsWrong && !said ? "font-bold text-danger" : "text-muted"
              }
            >
              {said ??
                whatIsWrong ??
                (phone ? null : t("pay.find.hint", { start }))}
            </p>
          )}
        </div>
      </Keypad>
      <div className="mt-2">
        {refusal === "not-on-payzo" ? (
          <Invite />
        ) : refusal === "too-many-people" ? (
          <Button wide onClick={() => void navigate({ to: "/pay" })}>
            {t("pay.find.chooseBefore")}
          </Button>
        ) : refusal === "no-linked-account" ? (
          <Link to="/link" className={buttonStyle({ wide: true })}>
            {t("home.link.button")}
          </Link>
        ) : answer?.error && !NOBODY.includes(refusal ?? "") ? (
          <Button
            wide
            busy={answer.isFetching}
            onClick={() => void answer.refetch()}
          >
            {t(answer.isFetching ? "error.retrying" : "error.retry", {
              ns: "ui",
            })}
          </Button>
        ) : (
          <Button
            wide
            notYet={!name}
            onClick={() => {
              if (!name || !whole) {
                if (!whole && !whatIsWrong)
                  setSaid(
                    phone
                      ? t("pay.find.missing", { count, number }) + needsZero
                      : t("pay.find.empty"),
                  )
                return
              }
              setDraft({
                person: { name, phone: whole },
                typed: "",
                note: "",
              })
              void navigate({ to: "/pay/amount" })
            }}
          >
            {t("pay.next")}
          </Button>
        )}
      </div>
    </>
  )
}

/**
 * A real field, so that a keyboard, a screen reader and the phone's own "paste" work as anywhere else. It lies over the digits
 * that people see, with a dot for each place that is still empty. The phone's keyboard stays away, because our keys are there.
 */
function PhoneInput({
  phone,
  onType,
  hasAnswer,
  isWrong,
  describedBy,
}: {
  phone: string
  onType: (text: string) => void
  /** Something else is the largest now. */
  hasAnswer: boolean
  /** No more digits can make it a number. The page says why. */
  isWrong: boolean
  /** The id of what the page says about the number. */
  describedBy: string
}) {
  const { t } = useTranslation()
  const look = useLook()
  const typed = typedPhoneText(phone, look)
  const isSmall = hasAnswer || typed.length > "+963 0944 123 456".length
  return (
    <div
      dir="ltr"
      className="@container relative mb-2 w-full rounded-field outline-offset-2 outline-ink has-focus-visible:outline-2"
    >
      <span
        aria-hidden
        className={`wrap-anywhere ${isSmall ? "text-phone-small" : "text-phone"} ${hasAnswer ? "" : "font-bold"}`}
      >
        {typed.replace(/[\s•]+$/, "")}
        <span className="text-muted">{/[\s•]*$/.exec(typed)}</span>
      </span>
      <input
        type="tel"
        inputMode="none"
        name="recipient"
        autoComplete="off"
        aria-label={t("pay.find.label")}
        aria-describedby={describedBy}
        aria-invalid={isWrong || undefined}
        className="absolute inset-0 w-full opacity-0"
        value={inDigits(phone, look)}
        onChange={({ currentTarget: input }) => {
          const { value, selectionStart } = input
          const before = value.slice(0, selectionStart ?? value.length)
          onType(value)
          // What doesn't count is taken out again, and then the browser would put the next digit at the end.
          const place = digitsIn(before).length + LONGEST
          queueMicrotask(() => {
            input.setSelectionRange(place, place)
          })
        }}
        // The keys below would take each digit a second time.
        onKeyDown={(event) => {
          event.stopPropagation()
        }}
      />
    </div>
  )
}

const Answer = ({
  title,
  large = false,
  children,
}: {
  title: ReactNode
  large?: boolean
  children: ReactNode
}) => (
  <>
    <p className={`font-bold text-balance ${large ? "text-2xl" : "text-xl"}`}>
      {title}
    </p>
    <p className="mt-1 max-w-xs text-muted">{children}</p>
  </>
)

/** Nobody to pay there, and why. */
function NotFound({ error }: { error: Error }) {
  const { t } = useTranslation()
  const look = useLook()
  switch (refusalOf(error)) {
    case "not-on-payzo":
      return (
        <Answer title={t("pay.find.notHere")}>
          {t("pay.find.notHereText")}
        </Answer>
      )
    case "own-number":
      return <Answer title={t("pay.find.own")}>{t("pay.find.ownText")}</Answer>
    case "invalid-phone":
      return (
        <Answer title={t("pay.find.invalid")}>
          {t("pay.find.invalidText")}
        </Answer>
      )
    case "too-many-people": {
      const { answer, retryAfterSeconds } =
        error instanceof ServerError ? error : {}
      const policy = answer?.headers.get("RateLimit-Policy")
      const most = /;q=(\d+)/.exec(policy ?? "")?.[1]
      const wait = waitText(retryAfterSeconds ?? 3600, look)
      return (
        <Answer title={t("pay.find.tooMany")}>
          {most
            ? t("pay.find.tooManyText", {
                number: inDigits(most, look),
                wait,
              })
            : t("pay.find.tooManyTextShort", { wait })}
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

/** For somebody who isn't on Payzo yet. The person chooses the way, and Payzo doesn't hear about it. */
function Invite() {
  const { t } = useTranslation()
  const [said, setSaid] = useState<string>()
  // Not in every browser on a computer, although the types say so.
  const canShare: boolean = "share" in navigator
  const invite = async () => {
    setSaid(undefined)
    const text = t("pay.find.invitation")
    const url = window.location.origin
    try {
      if (canShare) await navigator.share({ text, url })
      else {
        await navigator.clipboard.writeText(`${text} ${url}`)
        setSaid(t("pay.find.invited"))
      }
    } catch (error) {
      if (error instanceof DOMException && error.name === "AbortError") return // they changed their mind
      recordProblem(error)
      setSaid(t("pay.find.inviteFailed"))
    }
  }
  return (
    <>
      <p role="status" className="px-2 text-center not-empty:mb-2">
        {said}
      </p>
      <Button wide onClick={() => void invite()}>
        <Share aria-hidden />
        {t("pay.find.invite")}
      </Button>
    </>
  )
}
