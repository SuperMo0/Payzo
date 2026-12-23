import { TestMoney } from "@payzo/ui/test-money"
import { useMoney } from "./money"

/** Says that the money isn't real, for as long as it isn't. */
export function TestMoneyNote({ className }: { className?: string }) {
  return useMoney(({ isTest }) => isTest) ? (
    <TestMoney className={className} />
  ) : null
}
