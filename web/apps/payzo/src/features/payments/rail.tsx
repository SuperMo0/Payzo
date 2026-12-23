import { Amount } from "@payzo/ui/amount"
import { useTranslation } from "react-i18next"
import type { Page } from "./outcome-page"
import type { Place } from "./movement"
import { PLACES } from "./places"
import "./rail.css"
import "./outcome-words"

/** The hollows in which the money may be, or where it is expected. */
const RINGS: Partial<Record<Place, ("mine" | "theirs")[]>> = {
  nowhere: ["mine", "theirs"],
  going: ["theirs"],
  coming: ["mine"],
}

type RailProps = {
  page: Page
  amount: number
  /** My own bank. Nobody sees the other one's. */
  bank: string
  person: string
}

/** Shows where the money is. The words on the page say the same, so a screen reader leaves this out. */
export function Rail({ page, amount, bank, person }: RailProps) {
  const { t } = useTranslation()
  const place = PLACES[page]
  return (
    <div aria-hidden className="my-auto py-3 low:py-1">
      <div data-rail={place}>
        <span data-half="start" />
        <span data-half="end" />
        {RINGS[place]?.map((hollow) => (
          <span key={hollow} data-ring-at={hollow}>
            {place === "nowhere" ? <span data-maybe className="ball" /> : null}
          </span>
        ))}
        {place === "going" || place === "coming" ? (
          <span data-behind={place}>
            <span />
            <span />
            <span />
          </span>
        ) : null}
        {page === "returned" ? (
          <svg data-back viewBox="0 0 100 34">
            <path strokeDasharray=".1 7" d="M4 28H82a11 11 0 0 0 0-22H12" />
            <path d="M19-1 11 6l8 7" />
          </svg>
        ) : null}
        {place === "nowhere" ? null : (
          <span data-ball={place} className="ball" />
        )}
        <span data-amount={place} className="text-moved font-bold">
          <Amount amount={amount} smallSign />
        </span>
      </div>
      <div className="mt-2 flex justify-between gap-3 text-center text-sm text-muted">
        <span className="flex min-w-[34%] flex-col">
          <b className="text-base font-bold text-ink">{t("outcome.yours")}</b>
          <bdi>{bank}</bdi>
        </span>
        <bdi className="min-w-[34%] text-base font-bold text-ink">{person}</bdi>
      </div>
    </div>
  )
}
