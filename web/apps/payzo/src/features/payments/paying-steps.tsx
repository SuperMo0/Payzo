import { type ReactNode, useMemo, useState } from "react"
import { type Draft, PayingContext } from "./paying"

/** Around the steps of a payment. It keeps what was typed while somebody goes from one to the next, and back. */
export function PayingSteps({ children }: { children: ReactNode }) {
  const [draft, setDraft] = useState<Draft>()
  const [phone, setPhone] = useState("")
  const [approving, setApproving] = useState<string>()
  const [again, setAgain] = useState<string>()
  // eslint-disable-next-line
  if (draft) sessionStorage.setItem("draft", JSON.stringify(draft))
  const paying = useMemo(
    () => ({
      ...{ draft, setDraft, phone, setPhone },
      ...{ approving, setApproving, again, setAgain },
    }),
    [draft, phone, approving, again],
  )
  return <PayingContext value={paying}>{children}</PayingContext>
}
