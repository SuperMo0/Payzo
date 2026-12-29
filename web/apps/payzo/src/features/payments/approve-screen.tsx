import { Amount } from "@payzo/ui/amount"
import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { amountText, inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { PinPad } from "@payzo/ui/pin-pad"
import { Link, Navigate, useNavigate } from "@tanstack/react-router"
import { ScanFace, SearchX } from "lucide-react"
import {
  useEffect,
  useEffectEvent,
  useLayoutEffect,
  useRef,
  useState,
} from "react"
import { useTranslation } from "react-i18next"
import { useGetMe } from "@/shared/api/generated/me"
import type { IntentResponse, SamePayment } from "@/shared/api/generated/model"
import { useGetPaymentIntent } from "@/shared/api/generated/payment-intents"
import { problemOf, recordProblem, refusalOf } from "@/shared/api/problem-of"
import { useLock } from "@/shared/api/session"
import { useOffline } from "@/shared/connection/connection"
import { useLatePart } from "@/shared/late-part"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/customer-words"
import { AskPhone } from "./ask-phone"
import { usePayment } from "./asking"
import { kindOfMine } from "./kind"
import { PaymentsLocked } from "./may-pay"
import { rememberPin } from "./movement"
import { NoAnswerPage, OutcomePage } from "./outcome-page"
import { amountOf, type BackBecause, usePaying } from "./paying"
import { usePhoneSignature } from "./phone-signature"
import { SentPage } from "./sent-page"
import { ToPerson } from "./to-person"
import { useApprove } from "./use-approve"
import { useTitle } from "./use-title"
import "./pay-words"

/** How often to ask what became of an approval that nobody has answered. */
const ASK_AGAIN_MS = 2_000
/** And before anybody has approved it here, or while our server is down. */
const LOOK_AGAIN_MS = 10_000
/** After so many errors, the server is down. */
const IS_DOWN = 5

/** After this, the words say that it takes longer, and after that, a page does. The server says "checking" in between. */
const LONG_MS = 10_000
const TOO_LONG_MS = 15_000

/**
 * Shows what the server has prepared, takes Face ID or the PIN for exactly that, and says what became of it. The address has only the id of
 * the intent. So this screen says the same after a reload, or when the phone was locked in between. What it knows about an
 * approval stands outside of it (`Approval`, and `paymentId` in the server's answer about the intent): whoever goes back while
 * the request is on its way comes to another one of these screens.
 */
export function ApproveScreen({ intent: id }: { intent: string }) {
  const { t } = useTranslation()
  usePageTitle(t("pay.approve.title"))
  const look = useLook()
  const titleOf = useTitle()
  const isOffline = useOffline()
  const lock = useGetMe().data?.paymentLock
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  const { draft, setDraft, approval, setApproval, again } = usePaying()
  const isMine = approval?.intent === id
  const isLost =
    isMine && (approval.is === "unanswered" || approval.is === "notArrived")

  const intent = useGetPaymentIntent(id, {
    query: {
      staleTime: Infinity, // it never changes, but for whether it was approved
      // An approval can still arrive after the server has said that it has none, and another window can be faster than this one.
      refetchInterval: ({ state }) =>
        !state.data?.paymentId &&
        (isLost && state.errorUpdateCount < IS_DOWN
          ? ASK_AGAIN_MS
          : LOOK_AGAIN_MS),
      ...(isLost && { retry: false }), // it is asked again soon enough
    },
  })
  const { data, error } = intent
  const payment = data?.paymentId ?? undefined
  const { current, waited } = useSent(payment)
  /** How it stands with the approval, until there is a payment. */
  const stands = !payment && isMine ? approval.is : undefined
  const isUnanswered = stands === "unanswered"

  // The payment itself says all from here on, and what was typed for it is done.
  useEffect(() => {
    if (!payment) return
    setDraft(undefined)
    if (isMine) setApproval(undefined)
  }, [payment, isMine, setDraft, setApproval])

  // Whoever has read that nobody knows where the money is, sees it arrive in the same picture.
  const [hadPage, setHadPage] = useState(false)
  const isWaiting = current?.state === "sending"
  /** Which page there is, instead of the pad. */
  const page =
    current && !isWaiting
      ? kindOfMine(current)
      : isUnanswered || (payment && (isOffline || (hadPage && !current)))
        ? isOffline
          ? "offline"
          : "noAnswer"
        : waited >= TOO_LONG_MS || (isWaiting && hadPage) // the pad never comes back once a page has said more
          ? isWaiting
            ? "sending"
            : "noAnswer"
          : undefined
  if (page && page !== "completed" && !hadPage) setHadPage(true)

  const screen = () => {
    if (stands === "over")
      return draft ? (
        <Navigate {...amountOf(draft)} replace />
      ) : (
        <Gone why={approval!.says} />
      )
    if (!data) {
      if (refusalOf(error) === "unknown-intent") return <Gone />
      return error ? (
        <Unknown
          error={error}
          retrying={intent.isFetching}
          onRetry={() => void intent.refetch()}
        />
      ) : (
        <>
          <TopRow />
          <Loading className="flex grow">
            <Skeleton className="grow rounded-panel bg-surface" />
          </Loading>
        </>
      )
    }
    if (page === "completed" && !hadPage) return <SentPage payment={current!} />
    if (page === "offline" || page === "noAnswer")
      return <NoAnswerPage page={page} about={approvedOf(data)} />
    if (page) return <OutcomePage payment={current!} kind={page} isNow />
    const isAccepted = !!payment || stands === "asking"
    if (lock && !isAccepted) return <PaymentsLocked why={lock} />
    const same = isAccepted ? null : data.samePayment
    // The server would refuse this one, whatever they answer. So the next one asks, before anybody types a PIN for this one in vain.
    if (same?.wasPaidSince && same.mayPayAgain)
      return <BackToAmount intent={id} because="paidSince" />
    // "Yes" covers what had left the bank then. While another one is on its way, the server refuses this one all the same.
    if (same && (again !== id || !same.mayPayAgain))
      return <AskFirst intent={data} same={same} />
    // One and the same pad from the first digit until there is a page, so that nothing jumps and nobody's focus gets lost.
    return (
      <Approve
        intent={data}
        isAccepted={isAccepted}
        isLong={waited >= LONG_MS}
        says={
          stands === "notArrived"
            ? t(
                hasPasskey
                  ? "pay.approve.approveAgain"
                  : "pay.approve.notArrived",
              )
            : stands === "refused"
              ? approval!.says
              : undefined
        }
      />
    )
  }

  return (
    <>
      {isUnanswered ? (
        <UntilAnswered
          askedAt={intent.dataUpdatedAt}
          onAnswer={() => {
            setApproval({ intent: id, is: "notArrived" })
            setHadPage(false) // it begins again from the pad
          }}
        />
      ) : null}
      {screen()}
      {/* It stays while everything else changes, because screen readers only say what appears inside of such a place. */}
      <p role="status" className="sr-only">
        {page && data
          ? [
              page === "completed" && !hadPage
                ? t("outcome.arrived")
                : titleOf(page, current),
              t(page === "partBack" ? "outcome.partBack.where" : "outcome.to", {
                amount: amountText(data.amount, look),
                person: data.recipient,
              }),
            ].join(page === "partBack" ? ". " : " ")
          : null}
      </p>
    </>
  )
}

/** The payment that somebody has just approved, until the bank has answered. */
function useSent(payment: string | undefined) {
  const [waited, setWaited] = useState(0)
  useEffect(() => {
    if (!payment) return
    const timers = [LONG_MS, TOO_LONG_MS].map((time) =>
      setTimeout(() => {
        setWaited(time)
      }, time),
    )
    return () => {
      timers.forEach(clearTimeout)
    }
  }, [payment])
  const { data } = usePayment(payment)
  return { current: data, waited }
}

const approvedOf = ({ amount, recipient, from }: IntentResponse) => ({
  amount,
  person: recipient,
  account: from,
})

/** Waits until the server has said that it has no payment. If it has one, `ApproveScreen` shows that instead. */
function UntilAnswered({
  askedAt,
  onAnswer,
}: {
  /** When the server last said how the intent stands. */
  askedAt: number
  onAnswer: () => void
}) {
  const [before] = useState(askedAt) // what it said until now doesn't count
  const answered = useEffectEvent(onAnswer)
  useEffect(() => {
    if (askedAt > before) answered()
  }, [askedAt, before])
  return null
}

/** Whoever comes back here may have paid. So it says that first, and not only that nothing could be loaded. */
function Unknown({
  error,
  retrying,
  onRetry,
}: {
  error: Error
  retrying: boolean
  onRetry: () => void
}) {
  const { t } = useTranslation()
  return (
    <>
      <TopRow />
      <ErrorState
        heading="h1"
        problem={problemOf(error)}
        title={t("pay.approve.unknown")}
        retrying={retrying}
        onRetry={onRetry}
      >
        {t("pay.approve.unknownText")}
      </ErrorState>
    </>
  )
}

/** Where the way back leads: to the amount, unless a reload has forgotten what was typed. */
const useWayBack = () => {
  const { draft } = usePaying()
  return draft ? amountOf(draft) : ({ to: "/pay" } as const)
}

/** This one can't be approved any more, and nobody has typed a PIN yet. What was typed for it stands on the page of the amount. */
function BackToAmount({
  intent,
  because,
}: {
  intent: string
  because: BackBecause
}) {
  const { setDraft, setApproval } = usePaying()
  useLayoutEffect(() => {
    setDraft((draft) => draft && { ...draft, backBecause: because })
    setApproval({ intent, is: "over" })
  }, [intent, because, setDraft, setApproval])
  return null
}

/**
 * The same amount to the same person was paid already. That question comes before the pad, and not over it: until somebody has
 * answered, no digit counts, also if the question itself doesn't arrive.
 */
function AskFirst({
  intent,
  same,
}: {
  intent: IntentResponse
  same: SamePayment
}) {
  const navigate = useNavigate()
  const { approval, setApproval, setAgain } = usePaying()
  const back = useWayBack()
  const question = useLatePart(() => import("./same-payment"))
  const ask = useEffectEvent(question.open)
  useEffect(() => {
    ask()
  }, [])
  const { part } = question
  return (
    <>
      <TopRow back={back} />
      {question.hasFailed ? (
        <ErrorState
          heading="h1"
          problem="unreachable"
          onRetry={question.open}
        />
      ) : (
        <div className="flex grow flex-col rounded-panel panel p-5 text-center lowest:p-3">
          <Summary intent={intent} />
        </div>
      )}
      {part ? (
        <part.SamePaymentSheet
          same={same}
          onNo={() => void navigate({ ...back, replace: true })}
          onYes={() => {
            setAgain(intent.id)
            // "Wait for the first one" was true before this question came.
            if (approval?.is === "refused") setApproval(undefined)
          }}
        />
      ) : null}
    </>
  )
}

type ApproveProps = {
  intent: IntentResponse
  /** The approval is on its way, or the server has the payment. */
  isAccepted: boolean
  /** The bank takes long. */
  isLong: boolean
  /** Why they have to approve it once more. */
  says: string | undefined
}

/** Face ID or a fingerprint first, if this phone has it, and always the PIN. */
function Approve({ intent, isAccepted, isLong, says }: ApproveProps) {
  const { t } = useTranslation()
  const { approve, sayWhatFailed } = useApprove(intent)
  const { draft, approval, setApproval } = usePaying()
  const phone = usePhoneSignature(intent.id, isAccepted)
  // If Face ID is turned on in another window meanwhile, nobody loses the digits that they have typed: only the key in the corner comes.
  const [wantsPin, setWantsPin] = useState(!phone.isOn)
  const back = useWayBack()
  const pad = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(pad)
  useLayoutEffect(() => rememberPin, [])
  /** What the page says about the last try goes away with the next one, or with another way. */
  const beginAnew = () => {
    if (approval?.is === "refused") setApproval(undefined)
  }
  const askPhone = () => {
    setWantsPin(false)
    beginAnew()
    phone.ask((passkey) => approve(passkey && { passkey })).catch(sayWhatFailed)
  }
  const waitingFor = t(
    isLong ? "pay.approve.stillAsking" : "pay.approve.asking",
  )
  const summary = <Summary intent={intent} nameBefore={draft?.person.name} />
  return (
    <div ref={pad} className="flex grow flex-col">
      <TopRow back={isAccepted ? undefined : back} />
      {phone.isOn && !wantsPin ? (
        <AskPhone
          summary={summary}
          says={says}
          isAsking={phone.isAsking}
          waitingFor={isAccepted ? waitingFor : undefined}
          onAsk={askPhone}
          onPin={() => {
            phone.close()
            setWantsPin(true)
            beginAnew()
          }}
        />
      ) : (
        <PinPad
          autoFocus
          label={t("proof.pin")}
          // Why they need the PIN now says more than that the last try failed.
          initialError={phone.wasTurnedOff ? t("refused.no-passkey") : says}
          isAccepted={isAccepted}
          waitingFor={waitingFor}
          summary={summary}
          extraKey={
            phone.isOn
              ? {
                  icon: ScanFace,
                  label: t("pay.approve.byPhone"),
                  onPress: askPhone,
                }
              : undefined
          }
          onComplete={(pin) => approve({ pin })}
          onError={recordProblem}
        />
      )}
    </div>
  )
}

/** What somebody approves: to whom, how much, from where, and what it costs. */
export function Summary({
  intent: { recipient, amount, from, fee, note },
  nameBefore,
}: {
  intent: IntentResponse
  /** The name that they saw before, if it was another one. */
  nameBefore?: string
}) {
  const { t } = useTranslation()
  const look = useLook()
  return (
    <div className="flex w-full grow flex-col items-center justify-evenly gap-2 pb-4 low:pb-3 lowest:gap-0 lowest:pb-2">
      <div>
        <ToPerson name={recipient} />
        {nameBefore && nameBefore !== recipient ? (
          <p role="status" className="mt-1 font-bold text-warning">
            {t("pay.approve.wasNamed", { before: nameBefore })}
          </p>
        ) : null}
      </div>
      <div className="flex w-full flex-col items-center">
        <Amount amount={amount} large />
        <p className="flex flex-wrap justify-center gap-x-3 text-sm text-muted">
          {/* The digits too, because somebody can have two accounts at one bank. */}
          <span>
            {t("pay.approve.from", {
              bank: from.bank,
              digits: inDigits(from.ending, look),
            })}
          </span>
          <span>
            {fee === 0
              ? t("pay.approve.free")
              : t("pay.approve.fee", { fee: amountText(fee, look) })}
          </span>
        </p>
        {note ? (
          <p className="mt-1 max-w-full text-sm low:line-clamp-2">
            <bdi>{note}</bdi>
          </p>
        ) : null}
      </div>
    </div>
  )
}

/** Prepared too long ago, or by somebody else. Or nobody can approve it any more, and then it says why. */
function Gone({ why }: { why?: string }) {
  const { t } = useTranslation()
  return (
    <>
      <TopRow />
      <EmptyState
        heading="h1"
        icon={SearchX}
        title={t("pay.approve.gone")}
        action={
          <Link to="/pay" className={buttonStyle({ wide: true })}>
            {t("pay.approve.startAgain")}
          </Link>
        }
      >
        {why ?? t("pay.approve.goneText")}
      </EmptyState>
    </>
  )
}
