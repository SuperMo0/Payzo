import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { List, ListRow, Tile } from "@payzo/ui/list"
import { Sheet } from "@payzo/ui/sheet"
import { Landmark } from "lucide-react"
import { useTranslation } from "react-i18next"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import "@/shared/i18n/customer-words"
import "./pay-words"

/** From which of several accounts somebody pays. */
export function ChooseAccount({
  account,
  accounts,
  onChoose,
  onClose,
}: {
  /** The one that is chosen now. */
  account: LinkedAccountResponse
  accounts: LinkedAccountResponse[]
  onChoose: (account: string) => void
  onClose: () => void
}) {
  const { t } = useTranslation()
  const look = useLook()
  const hasSeveralNames = accounts.some(({ name }) => name !== account.name)
  return (
    <Sheet
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
      title={t("pay.amount.choose")}
    >
      <List className="-mx-3">
        {accounts.map((one) => (
          <ListRow
            key={one.id}
            render={
              <button
                type="button"
                aria-pressed={one === account}
                onClick={() => {
                  onChoose(one.id)
                  onClose()
                }}
              />
            }
            standsOut={one === account}
            start={<Tile icon={Landmark} />}
            title={one.bank}
            detail={
              <>
                {t("home.accounts.short", {
                  digits: inDigits(one.ending, look),
                })}
                {hasSeveralNames ? (
                  <bdi className="block">{one.name}</bdi>
                ) : null}
              </>
            }
          />
        ))}
      </List>
    </Sheet>
  )
}
