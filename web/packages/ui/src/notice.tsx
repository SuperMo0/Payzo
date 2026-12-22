import { cn } from "cn"
import type { LucideIcon } from "lucide-react"
import type { ReactNode } from "react"

const TONES = {
  calm: "bg-brand-soft text-brand-text",
  danger: "bg-danger-soft text-danger",
}

export type NoticeProps = {
  title: string
  children?: ReactNode
  /** One button, when there is something to do. */
  action?: ReactNode
  /** The first heading of a screen is an `h1`. Below a screen's title, this is an `h2`. */
  heading?: "h1" | "h2"
}

/** What takes the place of a screen's content. `EmptyState` and `ErrorState` are made with it. */
export function Notice({
  icon: Icon,
  tone,
  title,
  children,
  action,
  heading: Heading = "h2",
}: NoticeProps & { icon: LucideIcon; tone: keyof typeof TONES }) {
  return (
    <div className="flex grow flex-col items-center justify-center gap-2 text-center">
      <div
        aria-hidden
        className={cn(
          "mb-4 flex size-20 shrink-0 items-center justify-center rounded-full",
          TONES[tone],
        )}
      >
        <Icon className="size-8" strokeWidth={1.75} />
      </div>
      <Heading className="text-lg">{title}</Heading>
      {children ? <p className="max-w-xs text-muted">{children}</p> : null}
      {action ? <div className="mt-4">{action}</div> : null}
    </div>
  )
}
