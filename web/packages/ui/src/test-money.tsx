import { useTranslation } from "react-i18next"
import { cn } from "./lib/cn.ts"

/**
 * Says that the money on this screen isn't real. It goes on every screen while the system runs on test
 * banks, so that nobody takes a payment there for a real one.
 */
export function TestMoney({ className }: { className?: string }) {
  const { t } = useTranslation("ui")
  return (
    <p
      data-slot="test-money"
      className={cn(
        "w-fit rounded-full bg-surface px-3 py-2 text-center text-xs text-muted",
        className,
      )}
    >
      {t("testMoney")}
    </p>
  )
}
