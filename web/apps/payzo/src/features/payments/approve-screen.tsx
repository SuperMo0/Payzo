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
import { Link, useNavigate } from "@tanstack/react-router"
import { SearchX } from "lucide-react"
import {
  Suspense,
  useEffect,
  useEffectEvent,
  useLayoutEffect,
  useRef,
  useState,
} from "react"
import { useTranslation } from "react-i18next"
import * as z from "zod/mini"
import { getGetMeQueryOptions } from "@/shared/api/generated/me"
import type { IntentResponse } from "@/shared/api/generated/model"
import { useGetPaymentIntent } from "@/shared/api/generated/payment-intents"
import { pay, useGetPayment } from "@/shared/api/generated/payments"
import { problemOf, recordProblem, refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { useOffline } from "@/shared/connection/connection"
import { useErrorWords } from "@/shared/error-words"
import { usePageTitle } from "@/shared/page-title"
import { recordError } from "@/shared/telemetry/record-error"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/customer-words"
import { kindOf, paceOf } from "./kind"
import { fallOut, rememberPin } from "./movement"
import { MayPay } from "./may-pay"
import { NoAnswerPage, OutcomePage } from "./outcome-page"
import { amountOf, type BackBecause, usePaying, withKey } from "./paying"
import { SamePaymentSheet } from "./same-payment-lazy"
import { SentPage } from "./sent-page"
import { ToPerson } from "./to-person"
import "./pay-words"

/** What the server says about a wrong PIN besides. */
const WrongPin = z.object({ triesLeft: z.int() })

/** How often to ask what became of an approval that nobody has answered. */
const ASK_AGAIN_MS = 2_000
/** And before anybody has approved it here. */
const LOOK_AGAIN_MS = 10_000

/** After this, the words say that it takes longer, and after that, a page does. The server says "checking" in between. */
const LONG_MS = 10_000
const TOO_LONG_MS = 15_000

/**
 * Shows what the server has prepared, takes the PIN for exactly that, and says what became of it. The address has only the id of
 * the intent. So this screen says the same after a reload, or when the phone was locked in between.
 */
export function ApproveScreen({ intent: id }: { intent: string }) {
  const { t } = useTranslation()
  usePageTitle(t("pay.approve.title"))
  const look = useLook()
  const isOffline = useOffline()
  const { approving, setApproving } = usePaying()
  /** The approval is on its way, sent from here. */
  const [isAsking, setAsking] = useState(false)
  /** The payment, from the answer to the approval. */
  const [sent, setSent] = useState<string>()
  /** No answer came, and then the server said that it has no payment. */
  const [notArrived, setNotArrived] = useState(false)
  /** It can't be approved any more, and after a reload nobody knows what had been typed for it. */
  const [isOver, setOver] = useState(false)

  /** Somebody has approved it, and no answer came. The payment is there, or not. Only the server knows. */
  const isUnanswered = approving === id && !isAsking && !sent
  const intent = useGetPaymentIntent(id, {
    query: {
      staleTime: Infinity, // it never changes, but for whether it was approved
      // An approval can still arrive after the server has said that it has none, and another window can be faster than this one.
      refetchInterval: ({ state }) =>
        !state.data?.paymentId &&
        isUnanswered &&
        (notArrived ? LOOK_AGAIN_MS : ASK_AGAIN_MS),
    },
  })
  const { data, error } = intent
  const payment = sent ?? data?.paymentId ?? undefined
  const { current, waited } = useSent(payment)

  // Whoever has read that nobody knows where the money is, sees it arrive in the same picture.
  const [hadPage, setHadPage] = useState(false)
  /** Which page there is, instead of the pad. */
  const page =
    current && current.state !== "sending"
      ? kindOf(current)
      : isUnanswered || (payment && (isOffline || (hadPage && !current)))
        ? isOffline
          ? "offline"
          : "noAnswer"
        : waited >= TOO_LONG_MS
          ? current
            ? "sending"
            : "noAnswer"
          : undefined
  if (page && page !== "completed" && !hadPage) setHadPage(true)

  const screen = () => {
    if (isOver) return <Gone />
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
    if (page) return <OutcomePage payment={current!} isNow />
    const pad = (
      <Approve
        intent={data}
        notArrived={notArrived}
        isAccepted={!!payment}
        isLong={waited >= LONG_MS}
        onAsking={(isAsking) => {
          setAsking(isAsking)
          if (isAsking) setApproving(id)
        }}
        onSent={setSent}
        onOver={() => {
          setOver(true)
        }}
        askAgain={async () => (await intent.refetch()).data}
      />
    )
    return payment ? pad : <MayPay>{pad}</MayPay>
  }

  return (
    <>
      {isUnanswered ? (
        <UntilAnswered
          askedAt={intent.dataUpdatedAt}
          onAnswer={() => {
            setApproving(undefined)
            if (payment) return
            setNotArrived(true)
            setHadPage(false) // it begins again from the pad
          }}
        />
      ) : null}
      {screen()}
      {/* It stays while everything else changes, because screen readers only say what appears inside of such a place. */}
      <p role="status" className="sr-only">
        {page
          ? `${t(page === "completed" && !hadPage ? "outcome.arrived" : `outcome.${page}.title`)} ${t(
              "outcome.to",
              {
                amount: amountText(data!.amount, look),
                person: data!.recipient,
              },
            )}`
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
  const { data } = useGetPayment(payment ?? "", {
    query: { enabled: !!payment, refetchInterval: paceOf },
  })
  return { current: data, waited }
}

const approvedOf = ({ amount, recipient, from }: IntentResponse) => ({
  amount,
  person: recipient,
  account: from,
})

/** Waits until the server has said whether it has the payment. */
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

type ApproveProps = {
  intent: IntentResponse
  notArrived: boolean
  /** The server has the payment. */
  isAccepted: boolean
  /** The bank takes long. */
  isLong: boolean
  onAsking: (isAsking: boolean) => void
  onSent: (payment: string) => void
  onOver: () => void
  /** Asks the server how the intent stands. */
  askAgain: () => Promise<IntentResponse | undefined>
}

function Approve({
  intent,
  notArrived,
  isAccepted,
  isLong,
  onAsking,
  onSent,
  onOver,
  askAgain,
}: ApproveProps) {
  const { t } = useTranslation()
  const look = useLook()
  const wordsFor = useErrorWords()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { draft, setDraft, approving, setApproving, again, setAgain } =
    usePaying()
  /** The pad starts again from nothing with each. */
  const [round, setRound] = useState(0)
  const back = draft ? amountOf(draft) : ({ to: "/pay" } as const)
  const isApproving = isAccepted || approving === intent.id
  const mustAsk = !!intent.samePayment && again !== intent.id && !isApproving

  const goBack = async (backBecause?: BackBecause) => {
    if (backBecause === "changed" && !draft) {
      onOver()
      return
    }
    if (draft) setDraft({ ...draft, backBecause })
    await navigate({ ...back, replace: true })
  }

  /** What to say about a refusal. Says nothing if something else comes. */
  const explain = async (error: unknown) => {
    const refusal = refusalOf(error)
    // Only a refusal that has a name says that nothing was sent. After an error of ours, whatever it is called, an answer that
    // got lost, or one that makes no sense, the payment can be there. So the page says that nobody knows, and asks.
    const isOurs = error instanceof ServerError && error.status >= 500
    if (!refusal || refusal === "request-running" || isOurs) {
      recordError(error)
      return undefined
    }
    setApproving(undefined)
    switch (refusal) {
      case "intent-over":
        await goBack("tookTooLong")
        return undefined
      case "recipient-changed":
        await goBack("changed")
        return undefined
      case "same-payment-underway": {
        // Another window was faster, so the question comes now.
        setAgain("")
        setRound(round + 1)
        await askAgain()
        return undefined
      }
      case "wrong-pin":
      case "payments-locked":
      case "sign-in-again": {
        const triesLeft =
          error instanceof ServerError
            ? WrongPin.safeParse(error.answer.body).data?.triesLeft
            : undefined
        fallOut()
        if (triesLeft)
          return t("pay.approve.wrong", {
            count: triesLeft,
            number: inDigits(String(triesLeft), look),
          })
        // It was the last one. `MayPay` shows the way out, as soon as the server has said which lock it is.
        const me = await queryClient
          .query({ ...getGetMeQueryOptions(), staleTime: 0 })
          .catch(() => undefined)
        return me?.paymentLock ? undefined : wordsFor(error)
      }
      default:
        return wordsFor(error)
    }
  }

  const pad = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(pad)
  useLayoutEffect(() => rememberPin, [])

  return (
    <div ref={pad} className="flex grow flex-col">
      <TopRow back={isApproving ? undefined : back} />
      <PinPad
        key={`${round} ${notArrived}`}
        autoFocus
        label={t("proof.pin")}
        initialError={notArrived ? t("pay.approve.notArrived") : undefined}
        isAccepted={isAccepted}
        waitingFor={t(
          isLong ? "pay.approve.stillAsking" : "pay.approve.asking",
        )}
        summary={<Summary intent={intent} nameBefore={draft?.person.name} />}
        onComplete={async (pin) => {
          onAsking(true)
          try {
            // Its key is the id of the intent, which can become one payment and no more. So a retry has the same key, also after
            // a reload, and nothing about the payment has to be kept on the phone for that.
            const payment = await pay(
              { intentId: intent.id, pin },
              withKey(crypto.randomUUID()),
            )
            onSent(payment.id)
            setDraft(undefined)
            setApproving(undefined)
            return undefined
          } catch (error) {
            return await explain(error)
          } finally {
            onAsking(false)
          }
        }}
        onError={recordProblem}
      />
      {intent.samePayment && mustAsk ? (
        <Suspense>
          <SamePaymentSheet
            same={intent.samePayment}
            onNo={() => void goBack()}
            onYes={() => {
              setAgain(intent.id)
            }}
          />
        </Suspense>
      ) : null}
    </div>
  )
}

/** What the PIN approves: to whom, how much, from where, and what it costs. */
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
          <span>{t("pay.approve.from", { bank: from.bank })}</span>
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

/** Prepared too long ago, or by somebody else. */
function Gone() {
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
        {t("pay.approve.goneText")}
      </EmptyState>
    </>
  )
}
