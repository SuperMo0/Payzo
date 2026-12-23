import { Button, buttonStyle } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { List, ListRow, Tile } from "@payzo/ui/list"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { useQueryClient } from "@tanstack/react-query"
import { Link } from "@tanstack/react-router"
import { Check, Landmark, type LucideIcon } from "lucide-react"
import { useId, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import {
  getAccountRemovalOptions,
  removeAccount,
} from "@/shared/api/generated/account-removals"
import {
  getGetLinkedAccountsQueryKey,
  useGetLinkedAccounts,
} from "@/shared/api/generated/linked-accounts"
import { getGetMeQueryKey } from "@/shared/api/generated/me"
import type { LinkedAccountResponse, Proof } from "@/shared/api/generated/model"
import {
  changeReceivingAccount,
  getReceivingAccountOptions,
} from "@/shared/api/generated/receiving-account"
import { problemOf, refusalOf } from "@/shared/api/problem-of"
import { useLock } from "@/shared/api/session"
import { useLastError } from "@/shared/api/use-last-error"
import { usePageTitle } from "@/shared/page-title"
import { ProofPad } from "@/shared/proof/proof-pad"
import { Question } from "@/shared/screen"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/customer-words"
import { AccountDetail } from "./account-detail"
import "./account-words"
import "./manage-words"

type Account = LinkedAccountResponse

/** What has just happened, and where money arrives now if that has changed. */
type Done = { removed: boolean; receivesAt?: Account }

/** One linked account: whether money arrives there, and how to remove it. */
export function AccountScreen({ id }: { id: string }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const accounts = useGetLinkedAccounts()
  const error = useLastError(accounts)
  const [done, setDone] = useState<Done>()

  if (done) return <DoneNotice {...done} />
  if (error)
    return (
      <>
        <TopRow back="/me" />
        <ErrorState
          heading="h1"
          problem={problemOf(error)}
          retrying={accounts.isFetching}
          onRetry={() => void accounts.refetch()}
        />
      </>
    )
  if (!accounts.data)
    return (
      <>
        <TopRow back="/me" />
        <Loading className="flex grow">
          <Skeleton className="grow rounded-panel bg-surface" />
        </Loading>
      </>
    )
  const account = accounts.data.find((one) => one.id === id)
  if (!account)
    return (
      <Message
        icon={Landmark}
        title={t("account.gone.title")}
        text={t("account.gone.text")}
      />
    )
  return (
    <Steps
      account={account}
      others={accounts.data.filter((one) => one !== account)}
      askAgain={async () => {
        const { data, error } = await accounts.refetch()
        if (error) throw error
        return data!
      }}
      onDone={(what) => {
        setDone(what)
        // The list and the name from before are wrong now. Nobody may see them again, also if asking for the new ones fails.
        for (const queryKey of [
          getGetLinkedAccountsQueryKey(),
          getGetMeQueryKey(),
        ])
          void queryClient.resetQueries({ queryKey })
      }}
    />
  )
}

type Step =
  | { name: "start"; problem?: string }
  | { name: "receive" }
  | { name: "choose" }
  | { name: "remove"; receiveAt?: Account }

/** Refusals that mean: the accounts aren't as this screen shows them. */
const OUT_OF_DATE = new Set<string | undefined>([
  "unknown-account",
  "choose-receiving-account",
  "account-cannot-receive",
])

type StepsProps = {
  account: Account
  others: Account[]
  /** Asks the server which accounts there are now. */
  askAgain: () => Promise<Account[]>
  onDone: (what: Done) => void
}

function Steps({ account, others, askAgain, onDone }: StepsProps) {
  const { t } = useTranslation()
  const wordsOf = useWordsOf()
  const [step, setStep] = useState<Step>({ name: "start" })
  // Where money can arrive once the chosen account is gone. Removing any other one leaves that choice as it is.
  const choices = account.isChosen
    ? others.filter(({ canReceive }) => canReceive)
    : []

  /**
   * After a refusal because the accounts aren't what this screen shows: another phone was faster, the first answer got lost, or
   * Payzo has stopped sending money to a bank. If the account itself is gone, `onGone` hears what there is now. Without it, this
   * screen says that it is gone.
   */
  const lookAgain = async (
    error: unknown,
    onGone?: (now: Account[]) => void,
  ): Promise<undefined> => {
    if (!OUT_OF_DATE.has(refusalOf(error))) throw error
    const now = await askAgain()
    if (now.some(({ id }) => id === account.id))
      setStep({ name: "start", problem: t("account.changed") })
    else onGone?.(now)
  }

  switch (step.name) {
    case "receive":
      return (
        <Approve
          account={account}
          what={t("account.approve.receive", wordsOf(account))}
          askForPasskey={() =>
            getReceivingAccountOptions({ account: account.id }).catch(
              (error: unknown) => lookAgain(error),
            )
          }
          onProof={async (proof) => {
            try {
              await changeReceivingAccount({ account: account.id, ...proof })
            } catch (error) {
              await lookAgain(error)
              return
            }
            onDone({ removed: false, receivesAt: account })
          }}
        />
      )
    case "choose":
      return (
        <ChooseReceiving
          accounts={choices}
          insteadOf={account}
          onChoose={(receiveAt) => {
            setStep({ name: "remove", receiveAt })
          }}
        />
      )
    case "remove": {
      const { receiveAt } = step
      const request = { account: account.id, receiveAt: receiveAt?.id }
      // Another phone can have removed it and chosen a different account to take its place.
      const onGone = (now: Account[]) => {
        onDone({
          removed: true,
          receivesAt: receiveAt && now.find(({ receives }) => receives),
        })
      }
      return (
        <Approve
          account={account}
          what={
            receiveAt
              ? t("account.approve.removeAndReceive", {
                  ...wordsOf(account),
                  otherBank: receiveAt.bank,
                  otherDigits: wordsOf(receiveAt).digits,
                })
              : t("account.approve.remove", wordsOf(account))
          }
          askForPasskey={() =>
            getAccountRemovalOptions(request).catch((error: unknown) =>
              lookAgain(error, onGone),
            )
          }
          onProof={async (proof) => {
            try {
              await removeAccount({ ...request, ...proof })
            } catch (error) {
              await lookAgain(error, onGone)
              return
            }
            onDone({ removed: true, receivesAt: receiveAt })
          }}
        />
      )
    }
    default:
      return (
        <Start
          account={account}
          others={others}
          problem={step.problem}
          onReceive={() => {
            setStep({ name: "receive" })
          }}
          onRemove={() => {
            setStep(
              choices.length > 0 ? { name: "choose" } : { name: "remove" },
            )
          }}
        />
      )
  }
}

/** The bank and the digits of an account, for a sentence. */
function useWordsOf() {
  const look = useLook()
  return ({ bank, ending }: Account) => ({
    bank,
    digits: inDigits(ending, look),
  })
}

type StartProps = {
  account: Account
  others: Account[]
  problem?: string
  onReceive: () => void
  onRemove: () => void
}

function Start({ account, others, problem, onReceive, onRemove }: StartProps) {
  const { t } = useTranslation()
  const wordsOf = useWordsOf()
  const screen = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(screen)
  const whatHappens = useId()
  const receiving = others.find(({ receives }) => receives)
  return (
    <Question
      back="/me"
      title={account.bank}
      text={t("home.accounts.ending", wordsOf(account))}
    >
      <div ref={screen} className="flex grow flex-col gap-3">
        <Card className="flex flex-col gap-4">
          {account.canReceive ? null : <p>{t("account.cannotReceive")}</p>}
          <p>
            {account.receives
              ? t("account.receivesHere")
              : receiving
                ? t("account.receivesElsewhere", wordsOf(receiving))
                : t("account.receivesNowhere")}
          </p>
          <p>
            {t(
              account.receives
                ? "account.name.seen"
                : account.canReceive && account.name !== receiving?.name
                  ? "account.name.then"
                  : "account.name.here",
            )}{" "}
            <bdi className="font-bold">{account.name}</bdi>
          </p>
          <p id={whatHappens} className="text-sm text-muted">
            {t("account.removeText")}
            {others.length > 0 ? null : ` ${t("account.last")}`}
          </p>
        </Card>
        {problem ? (
          <p role="alert" className="px-2 font-bold text-danger">
            {problem}
          </p>
        ) : null}
        <div className="mt-auto grid gap-2">
          {account.canReceive && !account.receives ? (
            <Button wide onClick={onReceive}>
              {t("account.receiveHere")}
            </Button>
          ) : null}
          <Button
            wide
            variant="secondary"
            aria-describedby={whatHappens}
            onClick={onRemove}
          >
            {t("account.remove")}
          </Button>
        </div>
      </div>
    </Question>
  )
}

/** Money arrives in the account that goes, or it should, so another one has to take its place. */
function ChooseReceiving({
  accounts,
  insteadOf,
  onChoose,
}: {
  accounts: Account[]
  insteadOf: Account
  onChoose: (account: Account) => void
}) {
  const { t } = useTranslation()
  const screen = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(screen)
  return (
    <Question
      back="/me"
      title={t("account.choose.title")}
      text={
        <>
          {t(insteadOf.receives ? "account.choose.text" : "accounts.nowhere")}
          {accounts.some(({ name }) => name !== insteadOf.name)
            ? ` ${t("account.choose.name")}`
            : null}
        </>
      }
    >
      <div ref={screen}>
        <List className="flex flex-col gap-2">
          {accounts.map((account) => (
            <ListRow
              key={account.id}
              onItsOwn
              render={
                <button
                  type="button"
                  onClick={() => {
                    onChoose(account)
                  }}
                />
              }
              start={<Tile icon={Landmark} />}
              title={account.bank}
              detail={<AccountDetail account={account} withName />}
              arrow
            />
          ))}
        </List>
      </div>
    </Question>
  )
}

/** Asks for Face ID or the PIN, and says for what. The proof goes with the request that does it. */
function Approve({
  account,
  what,
  askForPasskey,
  onProof,
}: {
  account: Account
  what: string
  askForPasskey: () => Promise<{ options?: unknown } | undefined>
  onProof: (proof: Proof) => Promise<unknown>
}) {
  const { t } = useTranslation()
  usePageTitle(account.bank)
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  return (
    <>
      <TopRow back="/me" />
      <ProofPad
        title={what}
        passkeyLabel={t("proof.passkey")}
        pinTitle={t("proof.pin")}
        hint={hasPasskey ? undefined : what}
        askForPasskey={askForPasskey}
        onProof={onProof}
      />
    </>
  )
}

function DoneNotice({ removed, receivesAt }: Done) {
  const { t } = useTranslation()
  const wordsOf = useWordsOf()
  const receives = receivesAt
    ? t("account.receivesNow.text", wordsOf(receivesAt))
    : ""
  return (
    <Message
      icon={Check}
      title={t(removed ? "account.removed.title" : "account.receivesNow.title")}
      text={removed ? `${t("account.removed.text")} ${receives}` : receives}
    />
  )
}

function Message({
  icon,
  title,
  text,
}: {
  icon: LucideIcon
  title: string
  text: string
}) {
  const { t } = useTranslation()
  usePageTitle(title)
  return (
    <>
      <TopRow />
      <EmptyState
        heading="h1"
        icon={icon}
        title={title}
        action={
          <Link
            to="/me"
            className={buttonStyle({ variant: "strong", wide: true })}
          >
            {t("account.back")}
          </Link>
        }
      >
        {text}
      </EmptyState>
    </>
  )
}
