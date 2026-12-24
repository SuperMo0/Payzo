import { useTranslation } from "react-i18next"
import "./pay-words"

/** Whom it is for. The name is the first thing to read, before and while somebody approves. */
export const ToPerson = ({ name }: { name: string }) => {
  const { t } = useTranslation()
  return (
    <h1 className="flex max-w-full flex-wrap items-baseline justify-center gap-x-2 text-2xl low:text-xl lowest:text-lg">
      <span className="text-lg font-medium text-muted lowest:text-base">
        {t("pay.amount.to")}
      </span>
      <bdi className="min-w-0">{name}</bdi>
    </h1>
  )
}
