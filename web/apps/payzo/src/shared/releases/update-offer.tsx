import { Button } from "@payzo/ui/button"
import { useTranslation } from "react-i18next"
import { OfferCard } from "@/shared/offer-card"
import "@/shared/i18n/customer-words"
import { decideLater, loadNewRelease, useNewRelease } from "./new-release"

/**
 * Offers a new release. Loading it loses whatever was typed, so this belongs only on screens where
 * nobody types, and last on them.
 */
export function UpdateOffer() {
  const { t } = useTranslation()
  const offered = useNewRelease(({ ready, later }) => ready && !later)
  const loading = useNewRelease(({ loading }) => loading)
  return (
    // Always in the page, because screen readers only say what appears inside of it.
    <div role="status">
      {offered ? (
        <OfferCard
          title={t("update.ready")}
          hide={t("update.later")}
          onHide={decideLater}
        >
          <Button variant="secondary" busy={loading} onClick={loadNewRelease}>
            {t("update.load")}
          </Button>
        </OfferCard>
      ) : null}
    </div>
  )
}
