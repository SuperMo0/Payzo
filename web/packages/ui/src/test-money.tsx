import { useTranslation } from "react-i18next"

/**
 * Says that the money on this screen isn't real. It goes on every screen while the system runs on test
 * banks, so that nobody takes a payment there for a real one.
 */
export function TestMoney() {
  const { t } = useTranslation("ui")
  return (
    <p
      data-slot="test-money"
      className="w-fit rounded-full bg-surface px-3 py-2 text-center text-xs text-muted"
    >
      {t("testMoney")}
    </p>
  )
}
