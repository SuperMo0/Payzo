import { cn } from "./lib/cn.ts"
import type { LucideIcon } from "lucide-react"
import type { ReactNode } from "react"

const TONES = {
  calm: "bg-control",
  danger: "bg-danger-soft text-danger",
}

export type NoticeProps = {
  /** The sign above the title, on a tile. */
  icon?: LucideIcon
  /** What stands there instead of a sign. A screen reader leaves it out. */
  picture?: ReactNode
  title: string
  children?: ReactNode
  /** One or two wide buttons, when there is something to do. */
  action?: ReactNode
  /** The first heading of a screen is an `h1`. Below a screen's title, this is an `h2`. */
  heading?: "h1" | "h2"
}

/**
 * What takes the place of a screen's content: a panel as high as there is room, and below it what to do.
 * `EmptyState` and `ErrorState` are made with it.
 */
export const Notice = ({
  icon: Icon,
  picture,
  tone,
  title,
  children,
  action,
  heading: Heading = "h2",
}: NoticeProps & { tone: keyof typeof TONES }) => (
  <div className="flex grow flex-col gap-3">
    <div className="flex grow flex-col items-center justify-center gap-2 rounded-panel panel p-5 text-center">
      <div aria-hidden className="mb-3">
        {Icon ? (
          <span
            className={cn(
              "flex size-20 items-center justify-center rounded-tile",
              TONES[tone],
            )}
          >
            <Icon className="size-9" />
          </span>
        ) : (
          picture
        )}
      </div>
      <Heading className="text-xl">{title}</Heading>
      {children ? <p className="max-w-xs text-muted">{children}</p> : null}
    </div>
    {action ? <div className="grid gap-2">{action}</div> : null}
  </div>
)
