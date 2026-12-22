import { Button } from "@payzo/ui/button"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Sheet } from "@payzo/ui/sheet"
import { Copy, Ellipsis, Share, TextAlignStart } from "lucide-react"
import { type ReactNode, useState } from "react"
import { Trans, useTranslation } from "react-i18next"
import { recordError } from "@/shared/telemetry/record-error"
import { useInstall } from "./install"
import "./install-words"

/**
 * The words in the iPhone's own menus, from Apple's guide for iOS 26 and 27. They are in the language
 * of the phone, which can be another one than the app's.
 */
const MENU_WORDS = {
  ar: {
    share: "مشاركة",
    addToHomeScreen: "إضافة إلى الشاشة الرئيسية",
    editActions: "تعديل الإجراءات",
    openAsWebApp: "فتح كتطبيق ويب",
    add: "إضافة",
  },
  en: {
    share: "Share",
    addToHomeScreen: "Add to Home Screen",
    editActions: "Edit Actions",
    openAsWebApp: "Open as Web App",
    add: "Add",
  },
}

/** Shows how to add the app on an iPhone or iPad, where only the person can do it. */
export function InstallGuide({
  open,
  onClose,
}: {
  open: boolean
  onClose: () => void
}) {
  const { t } = useTranslation()
  const inAnotherApp = useInstall(({ way }) => way === "safari-first")
  return (
    <Sheet
      open={open}
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
      title={t(inAnotherApp ? "install.safari.title" : "install.menu.title")}
    >
      {inAnotherApp ? <SafariFirst /> : <MenuSteps />}
    </Sheet>
  )
}

const iconInText = "inline-block size-[1.25em] align-text-bottom"

function MenuSteps() {
  const { t } = useTranslation()
  const phoneLanguage = navigator.language.startsWith("ar") ? "ar" : "en"
  const words = MENU_WORDS[phoneLanguage]
  const name = <b lang={phoneLanguage} className="font-semibold" />
  return (
    <ol className="flex flex-col gap-4">
      <Step number={1}>
        <Trans
          t={t}
          i18nKey="install.menu.share"
          values={{ name: words.share }}
          components={{
            name,
            share: <Share aria-hidden className={iconInText} />,
            lines: <TextAlignStart aria-hidden className={iconInText} />,
            more: <Ellipsis aria-hidden className={iconInText} />,
          }}
        />
      </Step>
      <Step number={2}>
        <Trans
          t={t}
          i18nKey="install.menu.add"
          values={{ name: words.addToHomeScreen, edit: words.editActions }}
          components={{ name }}
        />
      </Step>
      <Step number={3}>
        <Trans
          t={t}
          i18nKey="install.menu.confirm"
          values={{ open: words.openAsWebApp, name: words.add }}
          components={{ name }}
        />
      </Step>
    </ol>
  )
}

function Step({ number, children }: { number: number; children: ReactNode }) {
  const look = useLook()
  return (
    <li className="flex gap-3">
      <span
        aria-hidden
        className="flex size-8 shrink-0 items-center justify-center rounded-full bg-brand-soft font-heading text-initial font-semibold text-brand-text"
      >
        {inDigits(String(number), look)}
      </span>
      <p className="min-w-0 flex-1">{children}</p>
    </li>
  )
}

function SafariFirst() {
  const { t } = useTranslation()
  const [copied, setCopied] = useState<"yes" | "failed">()
  const address = window.location.origin

  const copy = async () => {
    setCopied(undefined) // so that a screen reader also says it the second time
    try {
      await navigator.clipboard.writeText(address)
      setCopied("yes")
    } catch (error) {
      recordError(error)
      setCopied("failed")
    }
  }

  return (
    <>
      <p>{t("install.safari.text")}</p>
      <p dir="ltr" className="mt-4 text-center font-semibold select-all">
        {address.replace(/^https?:\/\//, "")}
      </p>
      <Button wide className="mt-4" onClick={() => void copy()}>
        <Copy aria-hidden />
        {t("install.safari.copy")}
      </Button>
      <p role="status" className="mt-2 text-center text-sm text-muted">
        {copied === "yes" ? t("install.safari.copied") : null}
        {copied === "failed" ? t("install.safari.copyFailed") : null}
      </p>
    </>
  )
}
