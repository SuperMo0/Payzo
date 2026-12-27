import { Button } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { useLook } from "@payzo/ui/lib/look"
import { QrCode } from "@payzo/ui/qr-code"
import { Download, Share } from "lucide-react"
import { useEffect, useEffectEvent, useState } from "react"
import { useTranslation } from "react-i18next"
import { useMoney } from "@/shared/money"
import { canShare, fileOf, sharePicture } from "@/shared/picture"
import { recordError } from "@/shared/telemetry/record-error"
import { type CodePicture, drawCodePicture } from "./code-picture"
import "./my-code-words"
import "./my-code.css"
import { useAwake } from "./use-awake"

/** My code, and my full name as people see it who scan it. */
export function MyCode({ text, name }: { text: string; name: string }) {
  const { t } = useTranslation()
  const { language } = useLook()
  const isTest = useMoney(({ isTest }) => isTest)
  useAwake()
  const picture = {
    ...{ language, text, name },
    whatToDo: t("receive.onPicture"),
    testMoney: isTest ? t("receive.test") : undefined,
  }
  return (
    <>
      <Card className="flex grow flex-col items-center justify-center text-center">
        <div data-part="code">
          <QrCode text={text} label={t("receive.code")} />
        </div>
        <h2 className="mt-4 text-2xl low:text-xl">
          <bdi>{name}</bdi>
        </h2>
        <p className="mt-1 text-balance text-muted">{t("receive.hint")}</p>
      </Card>
      <ShareCode key={Object.values(picture).join()} picture={picture} />
    </>
  )
}

/** Gives a picture of it to somebody who isn't here. */
function ShareCode({ picture }: { picture: CodePicture }) {
  const { t } = useTranslation()
  /** Ready before the tap: a browser lets a page share only right after one. */
  const [file, setFile] = useState<File>()
  const [failed, setFailed] = useState(false)

  const draw = () =>
    drawCodePicture(picture)
      .then((canvas) => fileOf(canvas, "payzo-code.png"))
      .then(setFile)
      .catch((error: unknown) => {
        recordError(error)
        setFailed(true)
      })
  const drawFirst = useEffectEvent(draw)
  useEffect(() => void drawFirst(), [])

  const share = async () => {
    setFailed(false)
    if (!file) return draw() // it failed before
    try {
      await sharePicture(file)
    } catch (error) {
      recordError(error)
      setFailed(true)
    }
  }
  const isShareable = !!file && canShare(file)
  return (
    <div className="mt-2">
      {failed ? (
        <p role="alert" className="mb-2 px-2 text-center font-bold text-danger">
          {t("receive.failed")}
        </p>
      ) : null}
      <Button wide onClick={() => void share()}>
        {isShareable ? <Share aria-hidden /> : <Download aria-hidden />}
        {t(isShareable ? "receive.share" : "receive.save")}
      </Button>
    </div>
  )
}
