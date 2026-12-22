import { Button } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton, WaitingDots } from "@payzo/ui/loading"
import { Users } from "lucide-react"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Loading, empty and error" }

export const LoadingList = () => (
  <div className="p-6">
    <Loading className="flex flex-col gap-4">
      <Skeleton className="h-10 w-48" />
      {[1, 2, 3].map((row) => (
        <div key={row} className="flex items-center gap-3">
          <Skeleton className="size-11.5 rounded-tile" />
          <div className="flex min-w-0 flex-1 flex-col gap-2">
            <Skeleton className="h-4 w-32" />
            <Skeleton className="h-3 w-20" />
          </div>
          <Skeleton className="h-4 w-12" />
        </div>
      ))}
    </Loading>
  </div>
)

/** Somebody else has to answer, so nobody knows yet what comes. */
export const AskingSomebodyElse = () => {
  const words = useWords({ ar: "نسأل البنك", en: "Asking the bank" })
  return (
    <div className="p-3">
      <Card className="flex items-center justify-center gap-3">
        <p>{words}</p>
        <Loading>
          <WaitingDots />
        </Loading>
      </Card>
    </div>
  )
}

export const Empty = () => {
  const words = useWords({
    ar: {
      title: "لا أحد هنا بعد",
      text: "من تدفع لهم يظهرون هنا، لتصل إليهم بسرعة.",
      action: "ادفع لشخص",
    },
    en: {
      title: "Nobody here yet",
      text: "People you pay show up here, so you can find them quickly.",
      action: "Pay someone",
    },
  })
  return (
    <div className="flex min-h-dvh flex-col p-3">
      <EmptyState
        icon={Users}
        title={words.title}
        action={<Button wide>{words.action}</Button>}
      >
        {words.text}
      </EmptyState>
    </div>
  )
}

/** A screen about one number shows it, instead of a sign. */
export const OneNumber = () => {
  const words = useWords({
    ar: { title: "هل عمرك 18 سنة أو أكثر؟", yes: "نعم", no: "لا" },
    en: { title: "Are you 18 or older?", yes: "Yes", no: "No" },
  })
  return (
    <div className="flex min-h-dvh flex-col p-3">
      <EmptyState
        picture={<span className="text-giant font-bold">18</span>}
        title={words.title}
        action={
          <>
            <Button wide>{words.yes}</Button>
            <Button wide variant="secondary">
              {words.no}
            </Button>
          </>
        }
      />
    </div>
  )
}

function ErrorExample({ problem }: { problem: "unreachable" | "failed" }) {
  const [retrying, setRetrying] = useState(false)
  return (
    <div className="flex min-h-dvh flex-col p-3">
      <ErrorState
        heading="h1"
        problem={problem}
        retrying={retrying}
        onRetry={() => {
          setRetrying(true)
          setTimeout(() => {
            setRetrying(false)
          }, 1500)
        }}
      />
    </div>
  )
}

export const Unreachable = () => <ErrorExample problem="unreachable" />
export const Failed = () => <ErrorExample problem="failed" />

/** A problem the screen knows more about, below the screen's own title. */
export const KnownProblem = () => {
  const words = useWords({
    ar: {
      screen: "ربط حسابك",
      title: "لم يوافق البنك على الربط",
      text: "رقم هاتفك عند البنك غير الرقم الذي سجّلت به.",
      action: "اختر بنكاً آخر",
    },
    en: {
      screen: "Link your account",
      title: "The bank didn’t allow it",
      text: "Your bank has a different phone number from the one you signed up with.",
      action: "Choose another bank",
    },
  })
  return (
    <div className="flex min-h-dvh flex-col p-3">
      <h1 className="mb-3 text-lg">{words.screen}</h1>
      <ErrorState
        problem="failed"
        title={words.title}
        action={
          <Button wide variant="secondary">
            {words.action}
          </Button>
        }
      >
        {words.text}
      </ErrorState>
    </div>
  )
}
