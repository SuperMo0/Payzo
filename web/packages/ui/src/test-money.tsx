import { useTranslation } from "react-i18next"

/**
 * Says that the money on this screen isn't real. It goes at the top of every screen while the system runs
 * on test banks, so that nobody takes a payment there for a real one.
 */
export function TestMoney() {
  const { t } = useTranslation("ui")
  return (
    <p
      data-slot="test-money"
      className="bg-warning-soft px-6 py-1 text-center text-sm text-warning"
    >
      {t("testMoney")}
    </p>
  )
}
