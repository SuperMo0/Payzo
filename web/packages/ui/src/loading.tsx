import { useTimeout } from "@mantine/hooks"
import { type ReactNode, useState } from "react"
import { useTranslation } from "react-i18next"
import { cn } from "./lib/cn.ts"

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

/**
 * Three dots that jump one after the other, while somebody else has to answer, such as a bank. The words
 * beside them say who. For people who want no motion they stand still. Goes into `Loading`.
 */
export const WaitingDots = () => (
  <span data-slot="waiting" className="flex justify-center gap-2">
    <Dot className="motion-safe:animate-jump-1" />
    <Dot className="motion-safe:animate-jump-2" />
    <Dot className="motion-safe:animate-jump-3" />
  </span>
)

const Dot = ({ className }: { className: string }) => (
  <span
    className={cn("size-3 rounded-full border border-ink bg-ink", className)}
  />
)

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
