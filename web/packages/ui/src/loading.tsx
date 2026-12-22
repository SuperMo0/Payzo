import { useTimeout } from "@mantine/hooks"
import { cn } from "./lib/cn.ts"
import { type ReactNode, useState } from "react"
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
  useTimeout(
    () => {
      setSlow(true)
    },
    1000,
    { autoInvoke: true },
  )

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

/** A quiet shape as large as what it stands for, so nothing jumps when the real thing arrives. */
export function Skeleton({ className }: { className: string }) {
  return (
    <div
      className={cn(
        "max-w-full rounded-inner border border-transparent bg-control motion-safe:animate-pulse",
        className,
      )}
    />
  )
}
