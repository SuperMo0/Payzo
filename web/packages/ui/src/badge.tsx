import { cn } from "cn"
import type { ReactNode } from "react"

const TONES = {
  neutral: "bg-surface-strong text-ink",
  success: "bg-success-soft text-success",
  warning: "bg-warning-soft text-warning",
  danger: "bg-danger-soft text-danger",
}

type BadgeProps = { tone?: keyof typeof TONES; children: ReactNode }

/** A short status, such as "sent". The word says it all, and the colour only helps. */
export function Badge({ tone = "neutral", children }: BadgeProps) {
  return (
    <span
      data-slot="badge"
      className={cn(
        "inline-flex items-center rounded-full px-2 py-1 text-xs font-bold whitespace-nowrap",
        TONES[tone],
      )}
    >
      {children}
    </span>
  )
}
