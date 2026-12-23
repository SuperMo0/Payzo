import { Amount } from "@payzo/ui/amount"
import { Badge } from "@payzo/ui/badge"
import { Button, buttonStyle, IconButton } from "@payzo/ui/button"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { inDigits, waitText } from "@payzo/ui/lib/format"
import { changeLook, useLook } from "@payzo/ui/lib/look"
import { ListRow, Tile } from "@payzo/ui/list"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link } from "@tanstack/react-router"
import { Eye, EyeOff, Landmark } from "lucide-react"
import { type ReactNode, useRef } from "react"
import { useTranslation } from "react-i18next"
import { useGetBalance } from "@/shared/api/generated/linked-accounts"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import { refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { useLastError } from "@/shared/api/use-last-error"
import { useOffline } from "@/shared/connection/connection"
import "./account-words"

/** After this, a number is from before: the person may have bought something since. */
const COUNTS_FOR = 60_000

/** Asks the bank each time somebody looks, and remembers nothing afterwards. */
function useBalance(id: string) {
  const isOffline = useOffline()
  const balance = useGetBalance(id, {
    query: {
      staleTime: COUNTS_FOR,
      refetchOnWindowFocus: "always",
      gcTime: 0,
      retry: false, // the server has already asked the bank twice when there is no answer
    },
  })
  // After an error, a number from before would look like the one from now.
  const data = balance.error ? undefined : balance.data
  const error = useLastError({ error: balance.error, data })
  return {
    amount:
      data && !isOffline && !(balance.isStale && balance.isFetching)
        ? data.amount
        : undefined,
    /** It is from this minute. */
    isNow: !balance.isStale,
    problem: error || isOffline ? { error, isOffline } : undefined,
    isAsking: balance.isFetching,
    ask: () => void balance.refetch(),
  }
}
type Problem = NonNullable<ReturnType<typeof useBalance>["problem"]>

type LargeProps = {
  account: LinkedAccountResponse
  /** What else the person has. */
  others: LinkedAccountResponse[]
}

/** What is in the main account, as far as the bank says it and the person wants to see it. */
export function LargeBalance({ account, others }: LargeProps) {
  const { t } = useTranslation()
  const isHidden = useLook((look) => look.balance === "hidden")
  if (!account.showsBalance)
    return (
      <Center>
        <p className="text-xl font-bold">{t("balance.notShown.title")}</p>
        <p className="mb-4 text-muted">
          {t("balance.notShown.text", { bank: account.bank })}
        </p>
        <WhichAccount account={account} others={others} withHideButton />
      </Center>
    )
  if (isHidden)
    return (
      <Center>
        <HiddenBalance className="flex h-20 items-center text-2xl lowest:h-16" />
        <Label bank={account.bank} />
        <WhichAccount account={account} others={others} />
      </Center>
    )
  return <LargeLiveBalance account={account} others={others} />
}

const Center = ({ children }: { children: ReactNode }) => (
  <div className="flex flex-col items-center px-2 text-center">{children}</div>
)

function HiddenBalance({ className }: { className?: string }) {
  const { t } = useTranslation()
  return (
    <span role="img" aria-label={t("balance.hidden")} className={className}>
      ••••••
    </span>
  )
}

/** Hides every balance on Home, or shows them again. */
function HideButton() {
  const { t } = useTranslation()
  const isHidden = useLook((look) => look.balance === "hidden")
  return (
    <IconButton
      icon={isHidden ? EyeOff : Eye}
      label={t(isHidden ? "balance.show" : "balance.hide")}
      className="-my-1 bg-transparent"
      onClick={() =>
        void changeLook({ balance: isHidden ? "shown" : "hidden" })
      }
    />
  )
}

/** Whose money it is and where it lies, because Payzo never holds any. */
function Label({ bank, isNow = false }: { bank: string; isNow?: boolean }) {
  const { t } = useTranslation()
  return (
    <div className="mb-2 flex min-h-11 items-center gap-1 text-sm text-muted lowest:-my-1 lowest:leading-tight">
      <p>{t(isNow ? "balance.now" : "balance.at", { bank })}</p>
      <HideButton />
    </div>
  )
}

type WhichAccountProps = LargeProps & {
  /** Nothing above names the bank. That counts more now than where money arrives. */
  withBank?: boolean
  /** There is no `Label` above, whose button would hide the other balances. */
  withHideButton?: boolean
}

/** With several accounts: which one the large one is, and that money arrives there. */
function WhichAccount({
  account: { bank, ending, receives },
  others,
  withBank = false,
  withHideButton = false,
}: WhichAccountProps) {
  const { t } = useTranslation()
  const look = useLook()
  if (others.length === 0) return null
  return (
    <div className="-mt-2 mb-4 flex min-h-6 flex-wrap items-center justify-center gap-x-2 text-sm text-muted">
      {withBank ? <bdi>{bank}</bdi> : null}
      <p>{t("home.accounts.short", { digits: inDigits(ending, look) })}</p>
      {receives && !withBank ? <Badge>{t("accounts.receives")}</Badge> : null}
      {withHideButton && others.some(({ showsBalance }) => showsBalance) ? (
        <HideButton />
      ) : null}
    </div>
  )
}

function LargeLiveBalance({ account, others }: LargeProps) {
  const { amount, isNow, problem, isAsking, ask } = useBalance(account.id)
  if (problem)
    return (
      <Center>
        <NoBalance problem={problem} isAsking={isAsking} ask={ask} large />
        <WhichAccount
          account={account}
          others={others}
          withBank
          withHideButton
        />
      </Center>
    )
  return (
    <Center>
      {amount === undefined ? (
        <Loading className="flex h-20 items-center lowest:h-16">
          <Skeleton className="h-15 w-60" />
        </Loading>
      ) : (
        <p className="flex h-20 w-full items-center lowest:h-16">
          <Amount amount={amount} large counts />
        </p>
      )}
      <Label bank={account.bank} isNow={isNow} />
      <WhichAccount account={account} others={others} />
    </Center>
  )
}

type AccountRowProps = {
  account: LinkedAccountResponse
  /** Tells two accounts at one bank apart. */
  detail: ReactNode
}

/** Another account, in a list. */
export function AccountRow(props: AccountRowProps) {
  const { t } = useTranslation()
  const isHidden = useLook((look) => look.balance === "hidden")
  if (!props.account.showsBalance)
    return (
      <Row
        {...props}
        below={
          <p className="text-sm text-muted">{t("balance.notShown.title")}</p>
        }
      />
    )
  if (isHidden) return <Row {...props} end={<HiddenBalance />} />
  return <LiveAccountRow {...props} />
}

const Row = ({
  account,
  ...props
}: AccountRowProps & { end?: ReactNode; below?: ReactNode }) => (
  <ListRow start={<Tile icon={Landmark} />} title={account.bank} {...props} />
)

function LiveAccountRow(props: AccountRowProps) {
  const { t } = useTranslation()
  const { amount, problem, isAsking, ask } = useBalance(props.account.id)
  // The large one has said why already, and so has the line above the bar.
  if (problem?.isOffline)
    return (
      <Row
        {...props}
        end={
          <span className="font-medium text-muted">{t("balance.unknown")}</span>
        }
      />
    )
  if (problem)
    return (
      <Row
        {...props}
        below={<NoBalance problem={problem} isAsking={isAsking} ask={ask} />}
      />
    )
  return (
    <Row
      {...props}
      end={
        amount === undefined ? (
          <Loading>
            <Skeleton className="h-6 w-24" />
          </Loading>
        ) : (
          <Amount amount={amount} />
        )
      }
    />
  )
}

type NoBalanceProps = {
  problem: Problem
  isAsking: boolean
  ask: () => void
  /** In the place of the large number. */
  large?: boolean
}

/** Why there is no number, and what to do about it. */
function NoBalance({ problem, isAsking, ask, large = false }: NoBalanceProps) {
  const { t } = useTranslation()
  const look = useLook()
  const text = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(text) // the button goes away when trying again works
  const { error, isOffline } = problem
  const refusal = error && refusalOf(error)
  const why = isOffline
    ? "offline"
    : refusal === "link-ended"
      ? "ended"
      : refusal === "bank-silent"
        ? "silent"
        : refusal === "too-many-balances"
          ? "tooMany"
          : "failed"
  const seconds =
    error instanceof ServerError ? error.retryAfterSeconds : undefined
  return (
    <div
      ref={text}
      // Without a connection, the line above the bar has said so already.
      role={isOffline ? undefined : "alert"}
      className={large ? "mt-3 mb-5 flex flex-col items-center" : undefined}
    >
      <p className={large ? "text-2xl font-bold text-balance" : "font-bold"}>
        {t(`balance.${why}.title`)}
      </p>
      <p className="text-muted">
        {t(`balance.${why}.text`, { wait: waitText(seconds ?? 60, look) })}
      </p>
      {why === "ended" ? (
        // Not orange: the links of several accounts can have ended.
        <Link
          to="/link"
          className={`${buttonStyle({ variant: "secondary" })} mt-3`}
        >
          {t("balance.linkAgain")}
        </Link>
      ) : isOffline ? null : (
        <Button
          variant="secondary"
          className="mt-3"
          busy={isAsking}
          onClick={ask}
        >
          {t(isAsking ? "error.retrying" : "error.retry", { ns: "ui" })}
        </Button>
      )}
    </div>
  )
}
