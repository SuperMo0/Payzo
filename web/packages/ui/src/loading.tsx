import { cn } from "cn"
import { type ReactNode, useEffect, useState } from "react"
import { useTranslation } from "react-i18next"

/**
 * Goes around the `Skeleton`s that take the place of content while it loads. They appear after a
 * moment, so a fast answer doesn't make the screen flicker. The words for a screen reader come later
 * still, because it only reads out what changes.
 */
export function Loading({
  children,
  className,
}: {
  children: ReactNode
  className?: string
}) {
  const { t } = useTranslation("ui")
  const [slow, setSlow] = useState(false)
  useEffect(() => {
    const timer = setTimeout(() => {
      setSlow(true)
    }, 1000)
    return () => {
      clearTimeout(timer)
    }
  }, [])

  return (
    <>
      <span role="status" className="sr-only">
        {slow ? t("loading") : null}
      </span>
      <div aria-hidden className={cn("motion-safe:animate-appear", className)}>
        {children}
      </div>
    </>
  )
}

/** A grey shape as large as what it stands for, so nothing jumps when the real thing arrives. */
export function Skeleton({ className }: { className: string }) {
  return (
    <div
      className={cn(
        "max-w-full rounded-sm border border-transparent bg-surface-strong motion-safe:animate-pulse",
        className,
      )}
    />
  )
}
