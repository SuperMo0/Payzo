import { type ReactNode, useMemo, useState } from "react"
import { type Approval, type Draft, PayingContext } from "./paying"

/** Around the steps of a payment. It keeps what was typed while somebody goes from one to the next, and back. */
export function PayingSteps({ children }: { children: ReactNode }) {
  const [draft, setDraft] = useState<Draft>()
  const [phone, setPhone] = useState("")
  const [approval, setApproval] = useState<Approval>()
  const [again, setAgain] = useState<string>()
  const paying = useMemo(
    () => ({
      ...{ draft, setDraft, phone, setPhone },
      ...{ approval, setApproval, again, setAgain },
    }),
    [draft, phone, approval, again],
  )
  return <PayingContext value={paying}>{children}</PayingContext>
}
