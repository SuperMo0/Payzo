import { Button, buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Avatar, List, ListRow } from "@payzo/ui/list"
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
import type { LinkedAccountResponse, Proof } from "@/shared/api/generated/model"
import {
  changeReceivingAccount,
  getReceivingAccountOptions,
} from "@/shared/api/generated/receiving-account"
import { problemOf, refusalOf } from "@/shared/api/problem-of"
import { useLock } from "@/shared/api/session"
import { useLastError } from "@/shared/api/use-last-error"
import { BackLink } from "@/shared/back-link"
import { usePageTitle } from "@/shared/page-title"
import { ProofPad } from "@/shared/proof/proof-pad"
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
        <BackLink to="/me" />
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
      <Loading>
        <Skeleton className="h-40 rounded-lg" />
      </Loading>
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
    <>
      <BackLink to="/me" />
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
          // The list from before is wrong now. Nobody may see it again, also if asking for the new one fails.
          void queryClient.resetQueries({
            queryKey: getGetLinkedAccountsQueryKey(),
          })
        }}
      />
    </>
  )
}

type Step =
  | { name: "start"; problem?: string }
  | { name: "receive" }
  | { name: "choose" }
  | { name: "remove"; receiveAt?: Account }

type StepsProps = {
  account: Account
  others: Account[]
  /** Asks the server which accounts there are now. */
  askAgain: () => Promise<Account[]>
  onDone: (what: Done) => void
}

function Steps({ account, others, askAgain, onDone }: StepsProps) {
  const { t } = useTranslation()
  usePageTitle(account.bank)
  const wordsOf = useWordsOf()
  const [step, setStep] = useState<Step>({ name: "start" })

  switch (step.name) {
    case "receive":
      return (
        <Approve
          what={t("account.approve.receive", wordsOf(account))}
          askForPasskey={() =>
            getReceivingAccountOptions({ account: account.id })
          }
          onProof={async (proof) => {
            try {
              await changeReceivingAccount({ account: account.id, ...proof })
            } catch (error) {
              if (refusalOf(error) !== "unknown-account") throw error
              await askAgain() // and then this screen says that it is gone
              return
            }
            onDone({ removed: false, receivesAt: account })
          }}
        />
      )
    case "choose":
      return (
        <ChooseReceiving
          accounts={others}
          onChoose={(receiveAt) => {
            setStep({ name: "remove", receiveAt })
          }}
        />
      )
    case "remove": {
      const { receiveAt } = step
      const request = { account: account.id, receiveAt: receiveAt?.id }
      return (
        <Approve
          what={
            receiveAt
              ? t("account.approve.removeAndReceive", {
                  ...wordsOf(account),
                  otherBank: receiveAt.bank,
                  otherDigits: wordsOf(receiveAt).digits,
                })
              : t("account.approve.remove", wordsOf(account))
          }
          askForPasskey={() => getAccountRemovalOptions(request)}
          onProof={async (proof) => {
            try {
              await removeAccount({ ...request, ...proof })
            } catch (error) {
              const refusal = refusalOf(error)
              if (
                refusal !== "unknown-account" &&
                refusal !== "choose-receiving-account"
              )
                throw error
              // Another phone was faster, or the first answer got lost and the account is gone.
              const now = await askAgain()
              if (now.some(({ id }) => id === account.id)) {
                setStep({ name: "start", problem: t("account.changed") })
                return
              }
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
            const mustChoose = account.receives && others.length > 0
            setStep(mustChoose ? { name: "choose" } : { name: "remove" })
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
    <div ref={screen}>
      <h1 className="text-xl">{account.bank}</h1>
      <p className="mt-1 text-muted">
        {t("home.accounts.ending", wordsOf(account))}
      </p>
      {account.receives ? (
        <p className="mt-6">{t("account.receivesHere")}</p>
      ) : receiving ? (
        <p className="mt-6">
          {t("account.receivesElsewhere", wordsOf(receiving))}
        </p>
      ) : null}
      {problem ? (
        <p role="alert" className="mt-4 text-danger">
          {problem}
        </p>
      ) : null}
      <div className="mt-8 flex flex-col gap-3">
        {account.receives ? null : (
          <Button wide onClick={onReceive}>
            {t("account.receiveHere")}
          </Button>
        )}
        <Button
          wide
          variant="secondary"
          aria-describedby={whatHappens}
          onClick={onRemove}
        >
          {t("account.remove")}
        </Button>
      </div>
      <p id={whatHappens} className="mt-3 text-sm text-muted">
        {t("account.removeText")}
        {others.length > 0 ? null : ` ${t("account.last")}`}
      </p>
    </div>
  )
}

/** Money arrives in the account that goes, so another one has to take its place. */
function ChooseReceiving({
  accounts,
  onChoose,
}: {
  accounts: Account[]
  onChoose: (account: Account) => void
}) {
  const { t } = useTranslation()
  const screen = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(screen)
  return (
    <div ref={screen}>
      <h1 className="text-xl">{t("account.choose.title")}</h1>
      <p className="mt-2 text-muted">{t("account.choose.text")}</p>
      <List className="mt-6">
        {accounts.map((account) => (
          <ListRow
            key={account.id}
            render={
              <button
                type="button"
                onClick={() => {
                  onChoose(account)
                }}
              />
            }
            start={<Avatar icon={Landmark} />}
            title={account.bank}
            detail={<AccountDetail account={account} isOnly={false} />}
            arrow
          />
        ))}
      </List>
    </div>
  )
}

/** Asks for Face ID or the PIN, and says for what. The proof goes with the request that does it. */
function Approve({
  what,
  askForPasskey,
  onProof,
}: {
  what: string
  askForPasskey: () => Promise<{ options?: unknown }>
  onProof: (proof: Proof) => Promise<unknown>
}) {
  const { t } = useTranslation()
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  return (
    <ProofPad
      title={what}
      passkeyLabel={t("proof.passkey")}
      pinTitle={t("proof.pin")}
      hint={hasPasskey ? undefined : what}
      askForPasskey={askForPasskey}
      onProof={onProof}
    />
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
    <EmptyState
      heading="h1"
      icon={icon}
      title={title}
      action={
        <Link to="/me" className={buttonStyle()}>
          {t("account.back")}
        </Link>
      }
    >
      {text}
    </EmptyState>
  )
}
