import { useWindowEvent } from "@mantine/hooks"
import { ErrorState } from "@payzo/ui/error-state"
import { waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { List, ListRow, Tile } from "@payzo/ui/list"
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
import { withApproval } from "@/shared/proof/approval"
import { ApprovalPad } from "@/shared/proof/approval-pad"
import { Question } from "@/shared/screen"
import { TopRow } from "@/shared/top-row"
import "./words"

/** The person picks their bank, and the app goes to that bank's own page. */
export function ChooseBankScreen() {
  const { t } = useTranslation()
  const { chosen, problem, choose, approving, start } = useStart()
  if (approving)
    return (
      <>
        <TopRow back="/" />
        <ApprovalPad what="linkAccount" onApproved={start} />
      </>
    )
  return (
    <Question
      back="/"
      title={t("link.choose.title")}
      text={t("link.choose.text")}
    >
      {problem ? (
        <p role="alert" className="mb-4 px-2 font-bold text-danger">
          {problem}
        </p>
      ) : null}
      <Banks chosen={chosen} onChoose={choose} />
    </Question>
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
      <Loading className="flex flex-col gap-2">
        <Skeleton className="h-19 rounded-panel bg-surface" />
        <Skeleton className="h-19 rounded-panel bg-surface" />
      </Loading>
    )
  return (
    <List className="flex flex-col gap-2">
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
      onItsOwn
      render={
        <button
          type="button"
          aria-busy={busy || undefined}
          onClick={() => {
            onChoose(id)
          }}
        />
      }
      start={<Tile icon={Landmark} />}
      title={name}
      detail={busy ? t("link.choose.opening") : undefined}
      arrow
    />
  )
}
