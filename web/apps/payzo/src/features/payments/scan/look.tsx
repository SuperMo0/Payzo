import { Button, buttonStyle } from "@payzo/ui/button"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { Link } from "@tanstack/react-router"
import { Image, Smartphone } from "lucide-react"
import { useEffect, useEffectEvent, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import { FocusMovesOn } from "@/shared/focus-moves-on"
import { isInstalled, isOnApplePhone } from "@/shared/installed"
import { recordError } from "@/shared/telemetry/record-error"
import { CameraError } from "./camera"
import { lookForCodes, readPicture } from "./look-for-codes"
import { saysPayzo } from "./qr-text"
import "./scan.css"

type Problem = CameraError["problem"] | "noReader"

const isInFront = () => document.visibilityState === "visible"

/** The camera with a frame to aim at. For whoever can't use it, there are two other ways to the same person. */
export function Look({ onCode }: { onCode: (code: string) => void }) {
  const { t } = useTranslation()
  const video = useRef<HTMLVideoElement>(null)
  const place = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(place)

  /** What the page says about what was read, in place of what to do. */
  const [said, setSaid] = useState<string>()
  const [step, setStep] = useState<"asking" | "on" | "ready">("asking")
  const [problem, setProblem] = useState<Problem>()
  const [isSeen, setSeen] = useState(isInFront)
  const isOn = isSeen && !problem

  const hear = (texts: string[]) => {
    const code = texts.find(saysPayzo)
    if (code) onCode(code)
    else setSaid(t("scan.foreign"))
  }
  const start = useEffectEvent((signal: AbortSignal) => {
    lookForCodes(video.current!, signal, {
      onStep: setStep,
      onRead: hear,
    }).catch((error: unknown) => {
      if (signal.aborted) return
      const problem = error instanceof CameraError ? error.problem : "noReader"
      if (problem !== "notAllowed") recordError(error)
      setProblem(problem)
    })
  })
  useEffect(() => {
    if (!isOn) return
    const ending = new AbortController()
    start(ending.signal)
    return () => {
      ending.abort()
      setStep("asking")
    }
  }, [isOn])
  useEffect(() => {
    const onChange = () => {
      setSeen(isInFront())
      if (isInFront()) setProblem(undefined) // they can have allowed it meanwhile
    }
    document.addEventListener("visibilitychange", onChange)
    return () => {
      document.removeEventListener("visibilitychange", onChange)
    }
  }, [])

  return (
    <div ref={place} className="flex grow flex-col gap-2">
      <div className="flex grow flex-col rounded-panel panel">
        {problem ? null : (
          <div data-viewfinder className="relative grow">
            <video ref={video} aria-hidden muted playsInline />
            <Frame />
          </div>
        )}
        <div
          role="status"
          className={`flex flex-col items-center p-4 text-center ${problem ? "grow justify-center" : "min-h-20 justify-center"}`}
        >
          {problem ? <WhatHelps problem={problem} /> : null}
          {/* Also without a camera: somebody can have chosen a picture. */}
          {said && !problem ? (
            <p className={problem ? "mt-4 font-bold" : "font-bold"}>{said}</p>
          ) : problem ? null : (
            <p>{t(`scan.${step}`)}</p>
          )}
        </div>
      </div>
      {problem ? (
        <FocusMovesOn>
          <Button
            wide
            onClick={() => {
              setProblem(undefined)
            }}
          >
            {t("error.retry", { ns: "ui" })}
          </Button>
        </FocusMovesOn>
      ) : null}
      <div className="flex flex-wrap gap-2 *:not-[p]:min-w-fit *:not-[p]:flex-1">
        <FromPicture onTexts={hear} onSay={setSaid} />
        <Link to="/pay/phone" className={buttonStyle({ variant: "secondary" })}>
          <Smartphone aria-hidden />
          {t("scan.byPhone")}
        </Link>
      </div>
    </div>
  )
}

/** Four corners of a square, as large as there is room. The dark line around them shows on a white wall. */
const Frame = () => (
  <svg
    aria-hidden
    viewBox="0 0 100 100"
    fill="none"
    strokeLinecap="round"
    strokeLinejoin="round"
  >
    {(["#141b4d", "#fff"] as const).map((colour, i) => (
      <path
        key={colour}
        stroke={colour}
        strokeWidth={i === 0 ? 2.4 : 1.4}
        d="M12 28v-8a8 8 0 0 1 8-8h8M72 12h8a8 8 0 0 1 8 8v8M88 72v8a8 8 0 0 1-8 8h-8M28 88h-8a8 8 0 0 1-8-8v-8"
      />
    ))}
  </svg>
)

/** Why there is no camera, and what helps, in the words of the phone. */
function WhatHelps({ problem }: { problem: Problem }) {
  const { t } = useTranslation()
  const isApple = isOnApplePhone()
  return (
    <>
      <h2 className="text-xl">{t(`scan.${problem}.title`)}</h2>
      <p className="mt-2 max-w-xs text-muted">
        {problem === "notAllowed"
          ? t(
              isInstalled()
                ? isApple
                  ? "scan.notAllowed.inAppOnApple"
                  : "scan.notAllowed.inApp"
                : isApple
                  ? "scan.notAllowed.inBrowserOnApple"
                  : "scan.notAllowed.inBrowser",
            )
          : t(`scan.${problem}.text`)}
      </p>
    </>
  )
}

/** People send each other their code in a chat, and nobody can hold their camera in front of their own screen. The picture stays here. */
function FromPicture({
  onTexts,
  onSay,
}: {
  onTexts: (texts: string[]) => void
  onSay: (words: string | undefined) => void
}) {
  const { t } = useTranslation()
  const [isBusy, setBusy] = useState(false)
  const reading = useRef<AbortController>(undefined)
  useEffect(() => () => reading.current?.abort(), [])

  const read = async (picture: File) => {
    reading.current?.abort()
    const { signal } = (reading.current = new AbortController())
    setBusy(true)
    onSay(undefined)
    try {
      const texts = await readPicture(picture, signal)
      if (signal.aborted) return
      if (texts?.length) onTexts(texts)
      else onSay(t(texts ? "scan.nothingInPicture" : "scan.noPicture"))
    } catch (error) {
      if (signal.aborted) return
      recordError(error)
      onSay(t("scan.noReader.text"))
    }
    setBusy(false)
  }

  return (
    <label
      data-slot="button"
      aria-busy={isBusy || undefined}
      className={`${buttonStyle({ variant: "secondary" })} relative outline-offset-2 outline-ink has-focus-visible:outline-2`}
    >
      <Image aria-hidden />
      {t(isBusy ? "scan.readingPicture" : "scan.fromPicture")}
      <input
        type="file"
        accept="image/*"
        className="sr-only"
        onChange={({ currentTarget: input }) => {
          const [picture] = input.files ?? []
          input.value = "" // so that the same one can be chosen again
          if (picture) void read(picture)
        }}
      />
    </label>
  )
}
