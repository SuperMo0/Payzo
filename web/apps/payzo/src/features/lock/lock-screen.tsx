import { Wordmark } from "@payzo/ui/logo"
import { useTranslation } from "react-i18next"
import { useGetUnlockOptions, useUnlock } from "@/shared/api/generated/session"
import { unlocked } from "@/shared/api/session"
import { useOffline } from "@/shared/connection/connection"
import { usePageTitle } from "@/shared/page-title"
import { ProofPad } from "@/shared/proof/proof-pad"
import { TopRow } from "@/shared/top-row"

/**
 * Takes the place of every screen after five minutes without use. A web page can't ask for Face ID by
 * itself, so it has one button for it, with the PIN below. The server checks both, so nobody can unlock
 * without a connection.
 */
export function LockScreen() {
  const { t } = useTranslation()
  usePageTitle(t("lock.title"))
  const offline = useOffline()
  const getOptions = useGetUnlockOptions()
  const unlock = useUnlock()
  return (
    <>
      <TopRow>
        <Wordmark className="h-8" />
      </TopRow>
      <ProofPad
        title={t("lock.title")}
        passkeyLabel={t("lock.unlock")}
        pinTitle={t("lock.pin")}
        hint={offline ? t("lock.offline") : undefined}
        askForPasskey={() => getOptions.mutateAsync()}
        onProof={async (proof) => {
          await unlock.mutateAsync({ data: proof })
          unlocked()
        }}
      />
    </>
  )
}
