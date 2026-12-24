import { useTranslation } from "react-i18next"
import {
  useApprove,
  useGetApprovalOptions,
} from "@/shared/api/generated/approvals"
import type { ApprovalInAdvance } from "@/shared/api/generated/model"
import { useLock } from "@/shared/api/session"
import "@/shared/i18n/customer-words"
import { ProofPad } from "./proof-pad"

/**
 * Asks for the person's approval before something that a stranger with their open phone must not be
 * able to do. The server keeps the approval for the next request, for five minutes.
 */
export function ApprovalPad({
  what,
  why,
  onApproved,
}: {
  what: ApprovalInAdvance
  /** Why the person has to do it again. */
  why?: string
  /** Gets the approval, for the request that does it. */
  onApproved: (approval: string) => void | Promise<void>
}) {
  const { t } = useTranslation()
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  const getOptions = useGetApprovalOptions()
  const approve = useApprove()
  return (
    <ProofPad
      title={t("proof.title")}
      passkeyLabel={t("proof.passkey")}
      pinTitle={t("proof.pin")}
      hint={hasPasskey ? undefined : t("proof.title")}
      initialError={why}
      askForPasskey={() => getOptions.mutateAsync({ data: { for: what } })}
      onProof={async (proof) => {
        const { approval } = await approve.mutateAsync({
          data: { for: what, ...proof },
        })
        await onApproved(approval)
      }}
    />
  )
}
