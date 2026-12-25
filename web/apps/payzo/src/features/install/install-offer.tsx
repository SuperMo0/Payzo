import { Button } from "@payzo/ui/button"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { lazy, type ReactNode, Suspense, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import { useInstalled } from "@/shared/installed"
import { useLateOffer } from "@/shared/late-offer"
import { OfferCard } from "@/shared/offer-card"
import { recordError } from "@/shared/telemetry/record-error"
import { askQuestion, hideOffer, useInstall, useOffer } from "./install"
import "./install-words"

const loadGuide = () => import("./install-guide")
const LazyGuide = lazy(async () => ({
  default: (await loadGuide()).InstallGuide,
}))

/**
 * On Home: offers to add the app, until the person has looked at it or put it away. The next time they come, another offer can take
 * its place: never two at once, and never one right after the other.
 */
export function InstallOffer() {
  const { t } = useTranslation()
  const seen = useOffer(({ seen }) => seen)
  const [wasSeen] = useState(seen)
  const showNext = useLateOffer(({ show }) => show)
  const adding = useAdding()
  return (
    <>
      {!seen && adding.possible ? (
        <OfferCard
          title={t("install.title")}
          text={t("install.text")}
          hide={t("install.hide")}
          onHide={hideOffer}
        >
          <AddButton {...adding}>
            {t(adding.way === "question" ? "install.add" : "install.how")}
          </AddButton>
        </OfferCard>
      ) : wasSeen || !adding.possible ? (
        showNext?.(<AddButton {...adding}>{t("install.how")}</AddButton>)
      ) : null}
      <Guide {...adding} />
    </>
  )
}

/** In Me: the same offer, for whoever wants it later. */
export function InstallEntry() {
  const { t } = useTranslation()
  const adding = useAdding()
  return (
    <>
      {adding.possible ? (
        <div>
          <AddButton wide {...adding}>
            {t("install.title")}
          </AddButton>
        </div>
      ) : null}
      <Guide {...adding} />
    </>
  )
}

type Step = "start" | "opening" | "guide" | "guideFailed" | "questionFailed"

/** What has happened since the tap. It ends with the screen, so nothing opens on the next one. */
function useAdding() {
  const installed = useInstalled()
  const found = useInstall(({ way }) => way)
  const way = installed ? null : found
  const [step, setStep] = useState<Step>("start")

  const start = async () => {
    const isQuestion = way === "question"
    setStep("opening")
    try {
      await (isQuestion ? askQuestion() : loadGuide())
      hideOffer()
      setStep(isQuestion ? "start" : "guide")
    } catch (error) {
      recordError(error)
      setStep(isQuestion ? "questionFailed" : "guideFailed")
    }
  }

  return {
    way,
    step,
    // The browser's question can be asked only once, and then there is no way left. Until it is
    // answered, and when it fails, there is still something to show.
    possible: way !== null || step === "opening" || step === "questionFailed",
    start: () => void start(),
    close: () => {
      setStep("start")
    },
  }
}
type Adding = ReturnType<typeof useAdding>

function AddButton({
  way,
  step,
  start,
  wide,
  children,
}: Adding & { wide?: boolean; children: string }) {
  const { t } = useTranslation()
  return (
    <>
      {way ? (
        <FocusMovesOn>
          <Button
            variant="secondary"
            wide={wide}
            busy={step === "opening"}
            onClick={start}
          >
            {children}
          </Button>
        </FocusMovesOn>
      ) : null}
      {step === "guideFailed" || step === "questionFailed" ? (
        <p role="alert" className="mt-2 text-sm font-bold text-danger">
          {t(`install.${step}`)}
        </p>
      ) : null}
    </>
  )
}

/** When it goes away while it has the keyboard focus, the screen's content gets it. */
function FocusMovesOn({ children }: { children: ReactNode }) {
  const place = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(place)
  return (
    <div ref={place} className="grid">
      {children}
    </div>
  )
}

/** Fetched after the first tap. It stays afterwards, so that it can close smoothly. */
function Guide({ step, close }: Adding) {
  const [wanted, setWanted] = useState(false)
  const open = step === "guide"
  if (open && !wanted) setWanted(true)
  return wanted ? (
    <Suspense>
      <LazyGuide open={open} onClose={close} />
    </Suspense>
  ) : null
}
