import { Button, buttonStyle } from "@payzo/ui/button"
import { useDates } from "@payzo/ui/lib/dates"
import { amountText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Link } from "@tanstack/react-router"
import { Copy } from "lucide-react"
import { type ReactNode, useLayoutEffect, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import type { PaymentDetails } from "@/shared/api/generated/model"
import { usePageTitle } from "@/shared/page-title"
import { recordError } from "@/shared/telemetry/record-error"
import { TopRow } from "@/shared/top-row"
import { Fact, Facts, PaymentNumber } from "./facts"
import type { Kind } from "./kind"
import { growPanel } from "./list-movement"
import { bringsBar, roll, rollOn } from "./movement"
import { hasComeBack, PLACES } from "./places"
import { Rail } from "./rail"
import { ShareReceipt } from "./share-receipt"
import { useTitle } from "./use-title"
import "./outcome-words"
import "./payment-words"

/** Money that somebody has got has a page of its own, `ArrivedPage`. */
type Outcome = Exclude<Kind, "received">

/** What the page is about: how the payment stands, or that no answer came after somebody approved it. */
export type Page = Outcome | "offline" | "noAnswer"

/** What was approved. Without an answer, this is all that is known. */
export type Approved = {
  amount: number
  /** So much of it came back, or left my account again. */
  amountBack?: number | null
  person: string
  account: { bank: string }
}

type OutcomeProps = {
  /** Right after sending. Later there is a way back instead of "Done". */
  isNow?: boolean
  back?: "/" | "/receive" | "/activity"
}

/** What became of a payment, and where the money is. Everything on it comes from the server. */
export function OutcomePage({
  payment,
  kind,
  ...props
}: OutcomeProps & { payment: PaymentDetails; kind: Outcome }) {
  return (
    <PageOf
      {...props}
      page={kind}
      about={payment}
      words={useWordsOf(payment, kind)}
      facts={<FactsOf payment={payment} kind={kind} />}
      buttons={<Buttons payment={payment} kind={kind} isNow={!!props.isNow} />}
    />
  )
}

/** Somebody approved a payment, and no answer came. Nobody knows more than that. */
export function NoAnswerPage({
  page,
  about,
  ...props
}: OutcomeProps & { page: "offline" | "noAnswer"; about: Approved }) {
  const { t } = useTranslation()
  return (
    <PageOf
      {...props}
      isNow
      page={page}
      about={about}
      words={{
        where: t(`outcome.${page}.where`),
        advice: t(`outcome.${page}.advice`),
        more: t(`outcome.${page}.more`),
      }}
      buttons={<Done />}
    />
  )
}

type Words = { where: string; advice?: string; more?: string }

type PageOfProps = OutcomeProps & {
  page: Page
  about: Approved
  words: Words
  facts?: ReactNode
  buttons: ReactNode
}

/** More letters than this take two lines, and are smaller. */
const MOST_LETTERS = { ar: 13, en: 9 }

function PageOf({
  page,
  about,
  words: { where, advice, more },
  facts,
  buttons,
  isNow,
  back,
}: PageOfProps) {
  const { t } = useTranslation()
  usePageTitle(t("payment.title"))
  const look = useLook()
  const { amount, amountBack, person, account } = about
  const title = useTitle()(page, about)
  const isLong = title.length > MOST_LETTERS[look.language]
  const panel = usePanelMovement(page, !!isNow)
  const isIncoming = [
    ...["coming", "lost", "asking"],
    ...["partLeft", "allLeft"],
  ].includes(page)
  return (
    <>
      <TopRow back={isNow ? undefined : back}>
        {isNow ? null : (
          <p className="px-1 text-lg font-bold">{t("payment.title")}</p>
        )}
      </TopRow>
      <div
        ref={panel}
        data-moves-itself
        className="@container flex grow flex-col rounded-panel panel px-2 pt-6 pb-2 low:pt-4"
      >
        <div className="px-3 text-center">
          <h1 data-comes data-said={isLong ? "long" : "short"}>
            {title}
          </h1>
          <p data-comes className="mt-1 text-md font-medium">
            {where}
          </p>
          {/* For a part, the sentence above has it. */}
          {["partBack", "partLeft"].includes(page) ? null : (
            <p className="sr-only">
              {t(isIncoming ? "outcome.fromPerson" : "outcome.to", {
                amount: amountText(amount, look),
                person,
              })}
            </p>
          )}
        </div>
        {page === "stopped" ? (
          <div className="grow" />
        ) : (
          <Rail
            page={page}
            amount={amountBack ?? amount}
            bank={account.bank}
            person={person}
          />
        )}
        {advice ? (
          <p
            data-comes
            className="rounded-field stands-out px-4 py-3 text-base"
          >
            <b className="block text-md font-bold">{advice}</b>
            {more}
          </p>
        ) : null}
        <div data-comes className="px-4 pt-1">
          {facts}
        </div>
      </div>
      <div className="mt-2 flex flex-wrap gap-2 *:not-[p]:min-w-fit *:not-[p]:flex-1">
        {buttons}
      </div>
    </>
  )
}

/** The money comes from the PIN, or the panel out of the row that was tapped. After that, it goes where the page says. */
function usePanelMovement(page: Page, isNow: boolean) {
  const panel = useRef<HTMLDivElement>(null)
  const before = useRef<Page>(undefined)
  useLayoutEffect(() => {
    const last = before.current
    before.current = page
    if (last === page) return
    if (last) rollOn(panel.current!, PLACES[last], PLACES[page])
    else if (isNow) {
      window.scrollTo(0, 0) // the pad before it can be longer than the screen
      roll(panel.current!, PLACES[page], hasComeBack(page))
    } else growPanel(panel.current)
  }, [page, isNow])
  return panel
}

const useHasOtherAccounts = () => (useGetLinkedAccounts().data?.length ?? 0) > 1

/** The words for how it stands. A refusal says why, as far as the bank told us. */
function useWordsOf(payment: PaymentDetails, kind: Outcome): Words {
  const { t } = useTranslation()
  const { isToday, time, when } = useDates(recordError)
  const look = useLook()
  const hasOthers = useHasOtherAccounts()
  const { person, usuallyBy, isOverdue, isReported } = payment
  const amount = amountText(payment.amount, look)
  const { bank } = payment.account
  switch (kind) {
    case "refused": {
      const why = payment.reason ?? "other"
      return {
        where: t("outcome.refused.where"),
        advice: t(`outcome.why.${why}.advice`, { bank }),
        more:
          why === "notSentByPayzo"
            ? undefined // it isn't up to them, and trying again wouldn't help now
            : why === "notEnoughMoney" && !hasOthers
              ? t("outcome.why.notEnoughMoney.moreAlone")
              : t(`outcome.why.${why}.more`, { person }),
      }
    }
    case "settled":
    case "coming": {
      const by =
        usuallyBy &&
        !isOverdue &&
        (isToday(usuallyBy) ? time(usuallyBy) : when(usuallyBy))
      return {
        where: by
          ? t(`outcome.${kind}.whereBy`, { time: by })
          : t(`outcome.${kind}.where`),
        advice: t(`outcome.${kind}.advice`),
        more: t(`outcome.${kind}.more`),
      }
    }
    case "returned":
    case "partBack": {
      const isNotUsable = payment.reason === "accountNotUsable"
      return {
        where: t(`outcome.${kind}.where`, { amount, person }),
        advice: t(
          `outcome.why.${isNotUsable ? "accountNotUsable" : "unclear"}.advice`,
        ),
        more: isNotUsable
          ? t("outcome.why.accountNotUsable.more", { person })
          : kind === "returned"
            ? t("outcome.returned.more", { person })
            : undefined, // only a part of it, and nothing that somebody could do
      }
    }
    case "completed":
    case "partLeft":
    case "allLeft":
      return { where: t(`outcome.${kind}.where`, { amount, person }) }
    default:
      return {
        where: t(`outcome.${kind}.where`, { person }),
        advice: t(`outcome.${kind}.advice`, { person }),
        more:
          kind === "checking" && isReported
            ? t("outcome.checking.moreLong")
            : t(`outcome.${kind}.more`, { person }),
      }
  }
}

function FactsOf({
  payment,
  kind,
}: {
  payment: PaymentDetails
  kind: Outcome
}) {
  const { t } = useTranslation()
  const { when } = useDates(recordError)
  const { at, leftAt, backAt, note, number, direction } = payment
  const isIncoming = direction === "in"
  // For whoever waits for it, the day on which it left is the more useful one.
  const saysWhenItLeft =
    leftAt &&
    !isIncoming &&
    ["settled", "late", "returned", "partBack"].includes(kind)
  return (
    <Facts>
      <Fact
        name={t(saysWhenItLeft ? "outcome.facts.left" : "outcome.facts.when")}
      >
        {when(saysWhenItLeft ? leftAt : at)}
      </Fact>
      {backAt ? (
        <Fact
          name={t(isIncoming ? "outcome.facts.wentBack" : "outcome.facts.back")}
        >
          {when(backAt)}
        </Fact>
      ) : null}
      {note ? (
        <Fact
          name={t(
            isIncoming ? "outcome.facts.sendersNote" : "outcome.facts.note",
          )}
        >
          <bdi>{note}</bdi>
        </Fact>
      ) : null}
      <Fact name={t("outcome.facts.number")}>
        <PaymentNumber number={number} />
      </Fact>
    </Facts>
  )
}

/** Right after sending. The way back would lead to what was approved already. */
export function Done({ quiet = false }: { quiet?: boolean }) {
  const { t } = useTranslation()
  return (
    <Link
      {...bringsBar}
      to="/"
      replace
      className={buttonStyle({
        variant: quiet ? "secondary" : "strong",
        wide: true,
      })}
    >
      {t("outcome.do.done")}
    </Link>
  )
}

/** What somebody can do about it. The first is the strong one, and none is orange: here, that is the money. */
function Buttons({
  payment,
  kind,
  isNow,
}: {
  payment: PaymentDetails
  kind: Outcome
  isNow: boolean
}) {
  switch (kind) {
    case "refused":
      return <AfterRefusal payment={payment} isNow={isNow} />
    case "completed":
    case "partBack":
    case "settled":
      return (
        <>
          {isNow ? <Done /> : null}
          <ShareReceipt payment={payment} quiet={isNow} />
        </>
      )
    case "late":
      return (
        <>
          <CopyNumber number={payment.number} />
          <ShareReceipt payment={payment} quiet />
          {isNow ? <Done quiet /> : null}
        </>
      )
    case "stopped":
      return (
        <>
          <CopyNumber number={payment.number} />
          {isNow ? <Done quiet /> : null}
        </>
      )
    default:
      return isNow ? <Done /> : null
  }
}

function AfterRefusal({
  payment: { id, reason },
  isNow,
}: {
  payment: PaymentDetails
  isNow: boolean
}) {
  const { t } = useTranslation()
  const hasOthers = useHasOtherAccounts()
  const strong = buttonStyle({ variant: "strong", wide: true })
  const again = (words: string) => (
    <Link
      to="/pay/again/$payment"
      params={{ payment: id }}
      replace={isNow}
      className={strong}
    >
      {words}
    </Link>
  )
  const done = isNow ? <Done quiet /> : null
  switch (reason) {
    case "notEnoughMoney":
      return (
        <>
          {again(t("outcome.do.change"))}
          {hasOthers ? (
            <Link
              to="/pay/again/$payment"
              params={{ payment: id }}
              state={{ fromAnotherAccount: true }}
              replace={isNow}
              className={buttonStyle({ variant: "secondary", wide: true })}
            >
              {t("outcome.do.fromAnother")}
            </Link>
          ) : (
            done
          )}
        </>
      )
    case "overBankLimit":
      return (
        <>
          {again(t("outcome.do.change"))}
          {done}
        </>
      )
    case "linkEnded":
      return (
        <>
          <Link to="/link" className={strong}>
            {t("outcome.do.link")}
          </Link>
          {done}
        </>
      )
    case "accountNotUsable":
    case "notSentByPayzo":
      return isNow ? <Done /> : null
    default:
      return (
        <>
          {again(t("outcome.do.again"))}
          {done}
        </>
      )
  }
}

function CopyNumber({ number }: { number: string }) {
  const { t } = useTranslation()
  const [said, setSaid] = useState<string>()
  const copy = async () => {
    setSaid(undefined) // so that a screen reader also says it the second time
    try {
      await navigator.clipboard.writeText(number)
      setSaid(t("outcome.do.copied"))
    } catch (error) {
      recordError(error)
      setSaid(t("outcome.do.copyFailed"))
    }
  }
  return (
    <>
      <p
        role="status"
        className="-mb-2 w-full px-2 text-center text-sm not-empty:mb-0"
      >
        {said}
      </p>
      <Button wide variant="strong" onClick={() => void copy()}>
        <Copy aria-hidden />
        {t("outcome.do.copy")}
      </Button>
    </>
  )
}
