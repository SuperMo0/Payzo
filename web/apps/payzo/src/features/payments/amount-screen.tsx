import { Amount } from "@payzo/ui/amount"
import { AmountEntry } from "@payzo/ui/amount-entry"
import { Button, buttonStyle } from "@payzo/ui/button"
import { ErrorState } from "@payzo/ui/error-state"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { typedFrom } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { typedAmount } from "@payzo/ui/lib/typed-amount"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { useQueryClient } from "@tanstack/react-query"
import {
  Link,
  Navigate,
  useLocation,
  useNavigate,
} from "@tanstack/react-router"
import { Pencil } from "lucide-react"
import {
  type ComponentProps,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
} from "react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import { getGetMeQueryOptions } from "@/shared/api/generated/me"
import type {
  IntentResponse,
  LinkedAccountResponse,
  MakeIntentRequest,
} from "@/shared/api/generated/model"
import {
  getGetPaymentIntentQueryKey,
  makePaymentIntent,
} from "@/shared/api/generated/payment-intents"
import { useGetPayment } from "@/shared/api/generated/payments"
import { problemOf, refusalOf } from "@/shared/api/problem-of"
import { useBalance } from "@/shared/balance"
import { useErrorWords } from "@/shared/error-words"
import "@/shared/i18n/customer-words"
import { useLatePart } from "@/shared/late-part"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import { growPanel } from "./list-movement"
import { type Draft, usePaying, withKey } from "./paying"
import { PayFrom } from "./pay-from"
import { ToPerson } from "./to-person"
import "./pay-words"

declare module "@tanstack/react-router" {
  interface HistoryState {
    /** The account that they paid from didn't have enough, so another one is chosen now. */
    fromAnotherAccount?: boolean
  }
}

/** For somebody who was just found by their number or their code. */
export function AmountScreen() {
  const { draft } = usePaying()
  // After a reload, or when the phone was locked, nobody knows any more who it was.
  return draft ? <AmountSteps draft={draft} /> : <Navigate to="/pay" replace />
}

/** For the person of an earlier payment. If the bank refused that one, everything is filled in as it was. */
export function PayAgainScreen({ payment: id }: { payment: string }) {
  const { draft } = usePaying()
  const { fromAnotherAccount = false } = useLocation().state
  const isHere = draft?.person.samePersonAs === id
  const payment = useGetPayment(id, {
    query: { enabled: !isHere, staleTime: Infinity },
  })
  if (isHere) return <AmountSteps draft={draft} />
  if (payment.error)
    return (
      <>
        <TopRow back="/pay" />
        <ErrorState
          heading="h1"
          problem={problemOf(payment.error)}
          retrying={payment.isFetching}
          onRetry={() => void payment.refetch()}
        />
      </>
    )
  if (!payment.data)
    return (
      <>
        <TopRow back="/pay" />
        <Loading className="flex grow">
          <Skeleton className="grow rounded-panel bg-surface" />
        </Loading>
      </>
    )
  const { person, direction, state, amount, note, account } = payment.data
  if (direction === "in") return <Navigate to="/pay" replace />
  const wasRefused = state === "refused"
  return (
    <AmountSteps
      draft={{
        person: { name: person, samePersonAs: id },
        typed: wasRefused ? typedFrom(amount) : "",
        note: wasRefused ? (note ?? "") : "",
        before: wasRefused
          ? { account, isWanted: !fromAnotherAccount }
          : undefined,
      }}
    />
  )
}

const loadSamePayment = () => import("./same-payment")

/** The account that pays: the one they chose, the one that they paid from before, or the one where money arrives. */
function chosenOf(
  accounts: LinkedAccountResponse[],
  from: string | undefined,
  { before }: Draft,
) {
  const chosen = accounts.find(({ id }) => id === from)
  if (chosen) return chosen
  const wasBefore = ({ bank, ending }: LinkedAccountResponse) =>
    bank === before?.account.bank && ending === before.account.ending
  const wanted = before
    ? accounts.filter((one) => wasBefore(one) === before.isWanted)
    : accounts
  return wanted.find(({ receives }) => receives) ?? wanted[0] ?? accounts[0]
}

function AmountSteps({ draft }: { draft: Draft }) {
  const { t } = useTranslation()
  usePageTitle(t("pay.amount.title")) // never a name: the browser keeps the titles of pages
  const look = useLook()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const wordsFor = useErrorWords()
  const { setDraft, setAgain } = usePaying()
  const accounts = useGetLinkedAccounts()
  /** The account that stood here first. If it goes away meanwhile, another one never takes its place without a word. */
  const [seen, setSeen] = useState<string>()
  const from = draft.from ?? seen
  const account = chosenOf(accounts.data ?? [], from, draft)
  if (account && !from) setSeen(account.id)
  const isGone = !!account && !!from && account.id !== from
  const hasNone = accounts.data?.length === 0
  // Asking a bank for a balance can cost something, so it isn't asked for somebody who hides it.
  const wantsBalance = !!account?.showsBalance && look.balance !== "hidden"
  const balance = useBalance(account?.id ?? "", wantsBalance)
  const [busy, setBusy] = useState(false)
  const [problem, setProblem] = useState(
    draft.backBecause && t(`pay.amount.${draft.backBecause}`),
  )
  /** Payzo pays nothing from the bank of this account now. */
  const [isStopped, setStopped] = useState(draft.backBecause === "bankStopped")
  const hasOtherBank =
    !account || accounts.data?.some(({ bank }) => bank !== account.bank)
  const [same, setSame] = useState<IntentResponse>()
  const sayItFailed = () => {
    setProblem(t("error.unreachable.whatToDo", { ns: "ui" }))
  }
  const question = useLatePart(loadSamePayment, { onFail: sayItFailed })
  /** What was asked last, if no answer came. Asking for the same again is the same request, and has the same key. */
  const unanswered = useRef<{ asked: string; key: string }>(undefined)

  useLayoutEffect(() => {
    growPanel(document.querySelector("main [data-slot=panel]"))
  }, [])
  useEffect(() => {
    loadSamePayment().catch(() => undefined) // ready before the tap; if it doesn't arrive, it is asked for again then
  }, [])

  const { person, typed, note } = draft
  const amount = typedAmount(typed)
  // Only a hint. The bank decides, and it can know better by the time it is asked.
  const isOver = balance.amount !== undefined && amount > balance.amount
  const change = (changes: Partial<Draft>) => {
    setProblem(undefined)
    setStopped(false)
    setDraft({ ...draft, backBecause: undefined, ...changes })
  }

  const goOn = async (intent: string) => {
    await navigate({ to: "/pay/approve/$intent", params: { intent } })
  }

  const prepare = async () => {
    if (!amount) {
      if (account) change({ from: account.id }) // they have read which one it is now
      setProblem(t("pay.amount.missing"))
      return
    }
    if (!account) return
    const request: MakeIntentRequest = {
      fromAccountId: account.id,
      phone: person.phone ?? null,
      samePersonAs: person.samePersonAs ?? null,
      code: person.code ?? null,
      amount,
      note: note || null,
    }
    const asked = JSON.stringify(request)
    if (unanswered.current?.asked !== asked)
      unanswered.current = { asked, key: crypto.randomUUID() }
    setBusy(true)
    change({ from: account.id })
    try {
      const intent = await makePaymentIntent(
        request,
        withKey(unanswered.current.key),
      )
      unanswered.current = undefined
      queryClient.setQueryData(getGetPaymentIntentQueryKey(intent.id), intent)
      if (intent.samePayment) {
        setSame(intent)
        question.open()
      } else await goOn(intent.id)
    } catch (error) {
      setProblem(await explain(error))
    } finally {
      setBusy(false)
    }
  }

  const explain = async (error: unknown) => {
    switch (refusalOf(error)) {
      case "payments-locked":
      case "sign-in-again":
        // The page for that takes the place of this one, as soon as the server has said why (`MayPay`).
        await queryClient
          .query({ ...getGetMeQueryOptions(), staleTime: 0 })
          .catch(() => undefined)
        return undefined
      case "unknown-account":
      case "no-linked-account":
        await accounts.refetch()
        return t("pay.amount.accountGone")
      case "bank-without-payments":
        setStopped(true)
        return t("pay.amount.bankStopped")
      case "not-on-payzo":
      case "cannot-receive":
      case "unknown-payment":
        return t("pay.amount.cantReceive")
      case "unknown-code":
        return t("pay.amount.codeGone")
      default:
        return wordsFor(error)
    }
  }

  return (
    <>
      <TopRow
        back={person.phone ? "/pay/phone" : person.code ? "/scan" : "/pay"}
      />
      <AmountEntry
        autoFocus
        label={t("pay.amount.label")}
        typed={typed}
        onTypedChange={(typed) => {
          change({ typed })
        }}
        error={
          // Before everything else, from which account they pay.
          hasNone
            ? t("pay.amount.noAccount")
            : isGone
              ? t("pay.amount.accountGone")
              : (problem ??
                (isOver && account
                  ? t("pay.amount.over", { bank: account.bank })
                  : undefined))
        }
        above={<ToPerson name={person.name} />}
      >
        <Link
          to="/pay/note"
          onClick={() => {
            setDraft({ ...draft, from })
          }}
          className="mt-auto flex min-h-11 max-w-full items-center gap-2 rounded-inner px-4 text-base text-muted"
        >
          <Pencil aria-hidden className="size-5 shrink-0" />
          {note ? (
            <>
              <span className="sr-only">{t("pay.note.change")}</span>
              <bdi className="min-w-0 truncate text-ink">{note}</bdi>
            </>
          ) : (
            t("pay.note.add")
          )}
        </Link>
        {account ? (
          <PayFrom
            account={account}
            accounts={accounts.data!}
            isNew={isGone}
            balance={
              !account.showsBalance ? undefined : look.balance === "hidden" ? (
                <span role="img" aria-label={t("balance.hidden")}>
                  ••••
                </span>
              ) : balance.amount !== undefined ? (
                <Amount amount={balance.amount} />
              ) : balance.problem ? (
                t("balance.unknown")
              ) : (
                <Skeleton className="mt-1 h-4 w-16 bg-surface" />
              )
            }
            // Of several others, nobody but the person knows which.
            mustChoose={
              !draft.from &&
              draft.before?.isWanted === false &&
              accounts.data!.length > 2
            }
            onChoose={(from) => {
              change({ from })
            }}
            onFail={sayItFailed}
          />
        ) : null}
      </AmountEntry>
      <div className="mt-2 flex">
        {hasNone || (isStopped && !hasOtherBank) ? (
          // Nothing on this page can help any more, only another account.
          <Link to="/link" className={buttonStyle({ wide: true })}>
            {t(hasNone ? "home.link.button" : "home.accounts.another")}
          </Link>
        ) : (
          <Next
            notYet={!amount}
            busy={busy || question.isComing}
            onClick={() => void prepare()}
          />
        )}
      </div>
      {same?.samePayment && question.part ? (
        <question.part.SamePaymentSheet
          same={same.samePayment}
          onNo={question.close}
          onYes={() => {
            setAgain(same.id)
            void goOn(same.id)
          }}
        />
      ) : null}
    </>
  )
}

/** Its own part, because a link can take its place at the moment in which somebody presses it. */
function Next(props: ComponentProps<typeof Button>) {
  const { t } = useTranslation()
  const button = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(button)
  return (
    <div ref={button} className="flex grow">
      <Button wide {...props}>
        {t("pay.next")}
      </Button>
    </div>
  )
}
