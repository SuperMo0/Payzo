import { Avatar } from "@payzo/ui/list"
import { Card } from "@payzo/ui/card"
import { Landmark } from "lucide-react"
import { useTranslation } from "react-i18next"

/** The first thing a person reads. */
export function Welcome({ message }: { message: string }) {
  const { t } = useTranslation()
  return (
    <>
      <h1 className="mt-8 text-2xl">{message}</h1>
      <p className="mt-2 text-muted">{t("home.whatItDoes")}</p>
      <Card look="brand" className="mt-8 p-6">
        <h2 className="text-lg">{t("home.money.title")}</h2>
        <p className="mt-1">{t("home.money.text")}</p>
      </Card>
      <Card className="mt-4 flex items-start gap-3">
        <Avatar icon={Landmark} />
        <div>
          <h2 className="text-base">{t("home.bankAccount.title")}</h2>
          <p className="text-sm text-muted">{t("home.bankAccount.text")}</p>
        </div>
      </Card>
    </>
  )
}
