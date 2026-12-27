import { createFileRoute } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { NeedsBank } from "@/features/banks/needs-bank"
import { ReceiveScreen } from "@/features/receive/receive-screen"
import { Screen } from "@/shared/screen"

export const Route = createFileRoute("/_signed-in/receive")({
  component: Receive,
})

function Receive() {
  const { t } = useTranslation()
  return (
    <Screen title={t("home.receive")}>
      <NeedsBank>
        <ReceiveScreen />
      </NeedsBank>
    </Screen>
  )
}
