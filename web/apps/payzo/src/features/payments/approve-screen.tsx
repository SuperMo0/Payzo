import { Amount } from "@payzo/ui/amount"
import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { amountText, inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { PinPad } from "@payzo/ui/pin-pad"
import { useQueryClient } from "@tanstack/react-query"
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
import * as z from "zod/mini"
import { getGetMeQueryOptions, useGetMe } from "@/shared/api/generated/me"
import type {
  IntentResponse,
  Proof,
  SamePayment,
} from "@/shared/api/generated/model"
import {
  getGetPaymentIntentQueryKey,
  useGetPaymentIntent,
} from "@/shared/api/generated/payment-intents"
import { pay } from "@/shared/api/generated/payments"
import { problemOf, recordProblem, refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { useLock } from "@/shared/api/session"
import { useOffline } from "@/shared/connection/connection"
import { useErrorWords } from "@/shared/error-words"
import { useLatePart } from "@/shared/late-part"
import { usePageTitle } from "@/shared/page-title"
import { isMissingFile } from "@/shared/releases/missing-file"
import { recordError } from "@/shared/telemetry/record-error"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/customer-words"
import { AskPhone } from "./ask-phone"
import { usePayment } from "./asking"
import { kindOfMine } from "./kind"
import { PaymentsLocked } from "./may-pay"
import { fallOut, rememberPin } from "./movement"
import { NoAnswerPage, OutcomePage } from "./outcome-page"
import {
  amountOf,
  type Approval,
  type BackBecause,
  usePaying,
  withKey,
} from "./paying"
import { usePhoneSignature } from "./phone-signature"
import { SentPage } from "./sent-page"
import { ToPerson } from "./to-person"
import { useTitle } from "./use-title"
import "./pay-words"

/** What the server says about a wrong PIN besides. */
const WrongPin = z.object({ triesLeft: z.int() })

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
  const [wantsPin, setWantsPin] = useState(false)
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

/**
 * Sends the approval, and writes down what became of it where every screen reads it. The one that has sent it may be gone by then,
 * so nothing here looks at how that one was.
 */
function useApprove(intent: IntentResponse) {
  const { t } = useTranslation()
  const look = useLook()
  const wordsFor = useErrorWords()
  const queryClient = useQueryClient()
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  const { approval, setDraft, setApproval, setAgain } = usePaying()
  const { id } = intent
  const queryKey = getGetPaymentIntentQueryKey(id)

  const note = (is: Approval["is"], says?: string) => {
    setApproval({ intent: id, is, says })
    return says
  }
  /**
   * Nothing came of this try. But one from before the tap can still arrive late, and then the page goes on saying that. It never says that nothing was paid:
   * another window can have done it.
   */
  const noteFailed = () =>
    approval?.intent === id && approval.is === "notArrived"
      ? note("notArrived")
      : note("refused", t("pay.approve.failed"))
  /** It can't be approved any more. Whoever has typed something for it goes back to that, and reads why. */
  const isOver = (backBecause: BackBecause, says?: string) => {
    setDraft((draft) => draft && { ...draft, backBecause })
    return note("over", says)
  }

  /** For what is only wrong with the PIN. */
  const aboutThePin = (error: unknown) =>
    [wordsFor(error), hasPasskey ? t("proof.passkeyInstead") : ""]
      .join(" ")
      .trim()

  /**
   * What to say about a refusal. Says nothing if something else comes.
   * @param wasSent Whether the approval had left the phone. Until then, this one can't have paid anything.
   */
  const explain = async (error: unknown, wasSent: boolean) => {
    const refusal = refusalOf(error)
    // Only a refusal that has a name says that nothing was sent. After an error of ours, whatever it is called, an answer that
    // got lost, or one that makes no sense, the payment can be there. So the page says that nobody knows, and asks.
    const isOurs = error instanceof ServerError && error.status >= 500
    if (!refusal || refusal === "request-running" || isOurs) {
      if (wasSent) {
        recordError(error)
        return note("unanswered")
      }
      if (!isMissingFile(error)) return note("refused", wordsFor(error))
      recordError(error)
      return noteFailed()
    }
    switch (refusal) {
      case "intent-over":
        return isOver("tookTooLong")
      case "recipient-changed":
        return isOver("changed")
      case "same-payment-since":
        return isOver("paidSince")
      // They have removed the account since this was prepared, for example on another phone.
      case "unknown-account":
        return isOver("accountGone", t("pay.approve.accountGone"))
      // Payzo has stopped payments at one of the two banks since then, or the recipient has no account any more.
      case "bank-without-payments":
        return isOver("bankStopped", t("pay.amount.bankStopped"))
      case "not-on-payzo":
        return isOver("cantReceive", t("pay.amount.cantReceive"))
      case "same-payment-underway":
        // Another window was faster, so the question comes now. If it doesn't, these words say the same.
        setAgain("")
        await queryClient.refetchQueries({ queryKey })
        return note(
          "refused",
          `${t("pay.again.wait")}. ${t("pay.again.waitText")}`,
        )
      // Mostly it was only an old question: another window has asked since. So nobody reads that it wasn't their face. There is a new one by now.
      case "wrong-passkey":
      case "challenge-over":
        return noteFailed()
      case "wrong-pin":
      case "payments-locked":
      case "sign-in-again": {
        const triesLeft =
          error instanceof ServerError
            ? WrongPin.safeParse(error.answer.body).data?.triesLeft
            : undefined
        fallOut()
        if (triesLeft)
          return note(
            "refused",
            t("pay.approve.wrong", {
              count: triesLeft,
              number: inDigits(String(triesLeft), look),
            }),
          )
        // It was the last one. `PaymentsLocked` shows the way out, as soon as the server has said which lock it is.
        const me = await queryClient
          .query({ ...getGetMeQueryOptions(), staleTime: 0 })
          .catch(() => undefined)
        return note("refused", me?.paymentLock ? undefined : aboutThePin(error))
      }
      case "too-many-pins":
        return note("refused", aboutThePin(error))
      default:
        return note("refused", wordsFor(error))
    }
  }

  /** @param proof Nothing if the person has closed the phone's question. */
  const approve = async (proof?: Proof) => {
    if (!proof) return noteFailed()
    note("asking")
    try {
      // Its key is the id of the intent, which can become one payment and no more. So a retry has the same key, also after
      // a reload, and nothing about the payment has to be kept on the phone for that.
      const payment = await pay({ intentId: id, ...proof }, withKey(id))
      // What the server was asked before that is out of date, however late its answer comes.
      await queryClient.cancelQueries({ queryKey })
      const known = queryClient.setQueryData<IntentResponse>(
        queryKey,
        (intent) => intent && { ...intent, paymentId: payment.id },
      )
      // The app has forgotten all answers meanwhile, because somebody unlocked another tab. Then the server says it once more.
      if (!known) note("unanswered")
      return undefined
    } catch (error) {
      return await explain(error, true)
    }
  }
  return {
    approve,
    /** For what goes wrong before the phone has signed. */
    sayWhatFailed: (error: unknown) => explain(error, false),
  }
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
