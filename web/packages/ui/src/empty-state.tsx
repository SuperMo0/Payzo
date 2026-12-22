import type { LucideIcon } from "lucide-react"
import type { ReactNode } from "react"

type EmptyStateProps = {
  icon: LucideIcon
  title: string
  /** What this place is for, and what the person can do now. */
  children?: ReactNode
  /** One button, when there is something to do. */
  action?: ReactNode
}

/** Takes the place of content that isn't there yet. */
export function EmptyState({
  icon: Icon,
  title,
  children,
  action,
}: EmptyStateProps) {
  return (
    <div className="flex grow flex-col items-center justify-center gap-2 text-center">
      <div
        aria-hidden
        className="mb-4 flex size-20 items-center justify-center rounded-full bg-brand-soft text-brand-text"
      >
        <Icon className="size-8" strokeWidth={1.75} />
      </div>
      <h2 className="text-lg">{title}</h2>
      {children ? <p className="max-w-xs text-muted">{children}</p> : null}
      {action ? <div className="mt-4">{action}</div> : null}
    </div>
  )
}
