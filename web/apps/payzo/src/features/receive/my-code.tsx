import { Button } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { useLook } from "@payzo/ui/lib/look"
import { QrCode } from "@payzo/ui/qr-code"
import { Download, Share } from "lucide-react"
import { useTranslation } from "react-i18next"
import { useMoney } from "@/shared/money"
import { canShare, fileOf } from "@/shared/picture"
import { usePicture } from "@/shared/use-picture"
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
  const { share, isBusy, hasFailed } = usePicture(async () =>
    fileOf(await drawCodePicture(picture), "payzo-code.png"),
  )
  const isShareable = canShare()
  return (
    <div className="mt-2">
      {hasFailed ? (
        <p role="alert" className="mb-2 px-2 text-center font-bold text-danger">
          {t("receive.failed")}
        </p>
      ) : null}
      <Button wide busy={isBusy} onClick={() => void share()}>
        {isBusy ? null : isShareable ? (
          <Share aria-hidden />
        ) : (
          <Download aria-hidden />
        )}
        {t(isShareable ? "receive.share" : "receive.save")}
      </Button>
    </div>
  )
}
