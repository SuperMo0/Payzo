import { Button, IconButton } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { X } from "lucide-react"
import { lazy, Suspense, useId, useLayoutEffect, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import appIcon from "@/icons/app-icon.svg"
import { hideOffer, loadGuide, startAdding, useInstall } from "./install"

/** On Home: offers to add the app, until the person has looked at it or put it away. */
export function InstallOffer() {
  const shown = useInstall(({ way, offered }) => way !== null && offered)
  return (
    <>
      {shown ? <OfferCard /> : null}
      <Guide />
    </>
  )
}

/** In Me: the same offer, for whoever wants it later. */
export function InstallEntry() {
  const { t } = useTranslation()
  const way = useInstall(({ way }) => way)
  return (
    <>
      {way ? (
        <div>
          <AddButton wide>{t("install.title")}</AddButton>
        </div>
      ) : null}
      <Guide />
    </>
  )
}

function OfferCard() {
  const { t } = useTranslation()
  const title = useId()
  const way = useInstall(({ way }) => way)
  const card = useRef<HTMLElement>(null)

  // When the offer goes away, people who use a keyboard or a screen reader go on from the screen.
  useLayoutEffect(() => {
    const element = card.current
    return () => {
      if (element?.contains(document.activeElement))
        document.querySelector("main")?.focus({ preventScroll: true })
    }
  }, [])

  return (
    <section ref={card} aria-labelledby={title} className="mt-4">
      <Card>
        <div className="flex items-start gap-4">
          <img src={appIcon} alt="" className="size-12 shrink-0" />
          <div className="min-w-0 flex-1">
            <h2 id={title} className="text-base">
              {t("install.title")}
            </h2>
            <p className="mt-1 text-sm text-muted">{t("install.text")}</p>
          </div>
          <IconButton
            icon={X}
            label={t("install.hide")}
            className="-me-3 -mt-3 bg-transparent"
            onClick={hideOffer}
          />
        </div>
        <div className="mt-4">
          <AddButton>
            {t(way === "question" ? "install.add" : "install.how")}
          </AddButton>
        </div>
      </Card>
    </section>
  )
}

function AddButton({ wide, children }: { wide?: boolean; children: string }) {
  const { t } = useTranslation()
  const opening = useInstall(({ guide }) => guide === "opening")
  const failed = useInstall(({ failed }) => failed)
  return (
    <>
      {/* The browser's question can be asked only once. */}
      {failed === "question" ? null : (
        <Button
          variant="secondary"
          wide={wide}
          busy={opening}
          onClick={() => void startAdding()}
        >
          {children}
        </Button>
      )}
      {failed ? (
        <p role="alert" className="mt-2 text-sm text-danger">
          {t(`install.${failed}Failed`)}
        </p>
      ) : null}
    </>
  )
}

const LazyGuide = lazy(async () => ({
  default: (await loadGuide()).InstallGuide,
}))

/** Fetched after the first tap. It stays afterwards, so that it can close smoothly. */
function Guide() {
  const [wanted, setWanted] = useState(false)
  const open = useInstall(({ guide }) => guide === "open")
  if (open && !wanted) setWanted(true)
  return wanted ? (
    <Suspense>
      <LazyGuide />
    </Suspense>
  ) : null
}
