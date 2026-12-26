import { mergeProps } from "@base-ui/react/merge-props"
import { useRender } from "@base-ui/react/use-render"
import { ChevronRight, type LucideIcon } from "lucide-react"
import type { ComponentProps, ReactNode } from "react"
import { cn } from "./lib/cn.ts"

/** Rows on a panel, or each on one of its own. */
export const List = (props: ComponentProps<"ul">) => (
  <ul data-slot="list" {...props} />
)

type ListRowProps = Omit<useRender.ComponentProps<"div">, "title"> & {
  /** Usually a `Tile`. */
  start?: ReactNode
  title: ReactNode
  detail?: ReactNode
  /** The detail goes on below what is at the end, such as a note below an amount. */
  wideDetail?: boolean
  /** Usually an `Amount`, or a word that says what is chosen now. */
  end?: ReactNode
  endDetail?: ReactNode
  /** The arrow that says there is more behind this row. */
  arrow?: boolean
  /** It has a panel of its own, for a choice that matters. */
  onItsOwn?: boolean
  /** It stands out from the others on the same panel, for example because it isn't finished yet. */
  standsOut?: boolean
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
  wideDetail = false,
  end,
  endDetail,
  arrow = false,
  onItsOwn = false,
  standsOut = false,
  below,
  render,
  ...props
}: ListRowProps) {
  const theEnd = end ? (
    <span className="ms-auto text-end">
      <span className="block text-md font-bold">{end}</span>
      {endDetail ? (
        <span className="block text-sm text-muted">{endDetail}</span>
      ) : null}
    </span>
  ) : null
  const row = useRender({
    render,
    defaultTagName: "div",
    props: mergeProps<"div">(
      {
        className: cn(
          "flex min-h-17 w-full flex-wrap items-center gap-x-3 rounded-button px-3 py-2 text-start low:min-h-14.5 low:py-1 lowest:min-h-13",
          onItsOwn && "min-h-19 rounded-panel panel px-4",
          standsOut && "stands-out",
          render && "transition-colors active:bg-control",
        ),
        children: (
          <>
            {start}
            {/* With very large text, what is at the end moves to a line of its own. */}
            <span
              className={cn(
                "flex-1",
                wideDetail
                  ? "flex min-w-[min(100%,8.5em)] flex-wrap items-center gap-x-3"
                  : "min-w-[7em]",
              )}
            >
              <span
                className={cn(
                  "block text-md font-bold",
                  wideDetail && "min-w-[4em] flex-1",
                )}
              >
                {title}
              </span>
              {wideDetail ? theEnd : null}
              {detail ? (
                <span
                  className={cn(
                    "block text-sm text-muted",
                    wideDetail && "w-full",
                  )}
                >
                  {detail}
                </span>
              ) : null}
            </span>
            {wideDetail ? null : theEnd}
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
    <li className="relative isolate">
      {row}
      {below ? <div className="px-3 pb-3">{below}</div> : null}
    </li>
  )
}

/** A sign for what a row or a screen is about. People have none: they are their full names. */
export const Tile = ({ icon: Icon }: { icon: LucideIcon }) => (
  <span
    aria-hidden
    className="flex size-11.5 shrink-0 items-center justify-center rounded-tile bg-control"
  >
    <Icon className="size-5.5" />
  </span>
)
