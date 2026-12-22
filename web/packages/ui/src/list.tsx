import { mergeProps } from "@base-ui/react/merge-props"
import { useRender } from "@base-ui/react/use-render"
import { cn } from "cn"
import { ChevronRight, type LucideIcon } from "lucide-react"
import type { ComponentProps, ReactNode } from "react"

export function List({ className, ...props }: ComponentProps<"ul">) {
  return <ul data-slot="list" className={cn("-mx-2", className)} {...props} />
}

type ListRowProps = Omit<useRender.ComponentProps<"div">, "title"> & {
  /** Usually an `Avatar`. */
  start?: ReactNode
  title: ReactNode
  detail?: ReactNode
  /** Usually an `Amount`, or a word that says what is chosen now. */
  end?: ReactNode
  endDetail?: ReactNode
  /** The arrow that says there is more behind this row. */
  arrow?: boolean
  /** What belongs to this row and needs its whole width. It isn't part of what somebody taps. */
  below?: ReactNode
}

/**
 * One line of a `List`. To make it something to tap, give it a `<button>` or a link in `render`:
 * `render={<Link to="/pay" />}`.
 */
export function ListRow({
  start,
  title,
  detail,
  end,
  endDetail,
  arrow = false,
  below,
  render,
  ...props
}: ListRowProps) {
  const row = useRender({
    render,
    defaultTagName: "div",
    props: mergeProps<"div">(
      {
        className: cn(
          "flex min-h-16 w-full flex-wrap items-center gap-x-3 rounded-md px-2 py-2 text-start",
          render && "transition-colors active:bg-surface-strong",
        ),
        children: (
          <>
            {start}
            {/* With very large text, what is at the end moves to a line of its own. */}
            <span className="min-w-[6em] flex-1">
              <span className="block truncate font-semibold">{title}</span>
              {detail ? (
                <span className="block truncate text-sm text-muted">
                  {detail}
                </span>
              ) : null}
            </span>
            {end ? (
              <span className="ms-auto text-end">
                <span className="block font-semibold">{end}</span>
                {endDetail ? (
                  <span className="block text-sm text-muted">{endDetail}</span>
                ) : null}
              </span>
            ) : null}
            {arrow ? (
              <ChevronRight
                aria-hidden
                className="size-5 shrink-0 text-muted"
              />
            ) : null}
          </>
        ),
      },
      props,
    ),
  })
  return (
    <li>
      {row}
      {below ? <div className="px-2 pb-2">{below}</div> : null}
    </li>
  )
}

/** The circle at the start of a row: an icon, or the first letter of a name. */
export function Avatar({
  icon: Icon,
  name,
}: {
  icon?: LucideIcon
  name?: string
}) {
  return (
    <span
      aria-hidden
      className="flex size-11 shrink-0 items-center justify-center rounded-full bg-control font-heading text-initial font-semibold"
    >
      {Icon ? <Icon className="size-5" /> : name?.at(0)}
    </span>
  )
}
