import { IconButton, iconButtonStyle } from "@payzo/ui/button"
import { Link, type LinkProps } from "@tanstack/react-router"
import { ArrowLeft } from "lucide-react"
import type { ReactNode } from "react"
import { useTranslation } from "react-i18next"
import { TestMoneyNote } from "./test-money-note"

/**
 * The first thing on every screen: the way back, the screen's name or the logo, and whether the money is
 * only for trying things out.
 */
export function TopRow({
  back,
  end,
  children,
}: {
  /** The screen before this one. With `params` if its address has any. Or what to do, if that has no address of its own. */
  back?: LinkProps["to"] | Pick<LinkProps, "to" | "params"> | (() => void)
  /** Takes the place of the note about test money. The screen then shows that one itself. */
  end?: ReactNode
  children?: ReactNode
}) {
  const { t } = useTranslation()
  return (
    <header className="mb-3 flex min-h-11.5 flex-wrap items-center gap-3 px-1">
      {typeof back === "function" ? (
        <IconButton
          icon={ArrowLeft}
          label={t("back")}
          className="[&_svg]:size-5.5" // as large as in the link below
          onClick={back}
        />
      ) : back ? (
        <Link
          {...(typeof back === "string" ? { to: back } : back)}
          aria-label={t("back")}
          className={iconButtonStyle()}
        >
          <ArrowLeft aria-hidden className="size-5.5" />
        </Link>
      ) : null}
      {children}
      <div className="ms-auto">{end ?? <TestMoneyNote />}</div>
    </header>
  )
}
