import { useWindowEvent } from "@mantine/hooks"
import { ErrorState } from "@payzo/ui/error-state"
import { waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Avatar, List, ListRow } from "@payzo/ui/list"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Landmark } from "lucide-react"
import { useState } from "react"
import { useTranslation } from "react-i18next"
import { startLink } from "@/shared/api/generated/bank-links"
import { useGetBanks } from "@/shared/api/generated/banks"
import type { BankResponse } from "@/shared/api/generated/model"
import { problemOf, recordProblem, refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { useLastError } from "@/shared/api/use-last-error"
import { BackLink } from "@/shared/back-link"
import { usePageTitle } from "@/shared/page-title"
import { withApproval } from "@/shared/proof/approval"
import { ApprovalPad } from "@/shared/proof/approval-pad"
import "./words"

/** The person picks their bank, and the app goes to that bank's own page. */
export function ChooseBankScreen() {
  const { t } = useTranslation()
  usePageTitle(t("link.choose.title"))
  const { chosen, problem, choose, approving, start } = useStart()
  if (approving)
    return (
      <>
        <BackLink to="/" />
        <ApprovalPad what="linkAccount" onApproved={start} />
      </>
    )
  return (
    <>
      <BackLink to="/" />
      <h1 className="text-xl">{t("link.choose.title")}</h1>
      <p className="mt-2 text-muted">{t("link.choose.text")}</p>
      {problem ? (
        <p role="alert" className="mt-4 text-danger">
          {problem}
        </p>
      ) : null}
      <Banks chosen={chosen} onChoose={choose} />
    </>
  )
}

/**
 * Asks for an approval, starts a link with it, and leaves the app for the bank's page, in the same tab. An approval
 * begins one link, so whoever has to choose again approves again.
 */
function useStart() {
  const { t } = useTranslation()
  const look = useLook()
  const [approving, setApproving] = useState(false)
  /** Stays until the bank's page has taken the place of this one. */
  const [chosen, setChosen] = useState<string>()
  const [problem, setProblem] = useState<string>()

  // Whoever comes back with the browser's own button can choose again.
  useWindowEvent("pageshow", ({ persisted }) => {
    if (persisted) setChosen(undefined)
  })

  const explain = (error: unknown) => {
    switch (refusalOf(error)) {
      case "bank-silent":
        return t("link.choose.silent")
      case "too-many-links": {
        const seconds =
          error instanceof ServerError ? error.retryAfterSeconds : undefined
        return t("link.choose.tooMany", { wait: waitText(seconds ?? 60, look) })
      }
      case "link-refused":
      case "unknown-bank":
        return t("link.choose.refused")
      case "approval-needed":
        return t("refused.approval-needed")
      default: {
        const problem = recordProblem(error)
        return `${t(`error.${problem}.title`, { ns: "ui" })}. ${t(`error.${problem}.whatToDo`, { ns: "ui" })}`
      }
    }
  }

  const choose = (bankId: string) => {
    if (chosen) return
    setChosen(bankId)
    setProblem(undefined)
    setApproving(true)
  }

  const start = async (approval: string) => {
    setApproving(false)
    try {
      const { address } = await startLink(
        { bankId: chosen! },
        withApproval(approval),
      )
      window.location.assign(address)
    } catch (error) {
      setProblem(explain(error))
      setChosen(undefined)
    }
  }
  return { chosen, problem, choose, approving, start }
}

function Banks({
  chosen,
  onChoose,
}: {
  chosen: string | undefined
  onChoose: (bankId: string) => void
}) {
  const banks = useGetBanks()
  const error = useLastError(banks)
  if (error)
    return (
      <ErrorState
        problem={problemOf(error)}
        retrying={banks.isFetching}
        onRetry={() => void banks.refetch()}
      />
    )
  if (!banks.data)
    return (
      <Loading className="mt-6 flex flex-col gap-2">
        <Skeleton className="h-16 rounded-md" />
        <Skeleton className="h-16 rounded-md" />
      </Loading>
    )
  return (
    <List className="mt-6">
      {banks.data.map((bank) => (
        <BankRow
          key={bank.id}
          bank={bank}
          busy={chosen === bank.id}
          onChoose={onChoose}
        />
      ))}
    </List>
  )
}

function BankRow({
  bank: { id, name },
  busy,
  onChoose,
}: {
  bank: BankResponse
  busy: boolean
  onChoose: (bankId: string) => void
}) {
  const { t } = useTranslation()
  return (
    <ListRow
      render={
        <button
          type="button"
          aria-busy={busy || undefined}
          onClick={() => {
            onChoose(id)
          }}
        />
      }
      start={<Avatar icon={Landmark} />}
      title={name}
      detail={busy ? t("link.choose.opening") : undefined}
      arrow
    />
  )
}
