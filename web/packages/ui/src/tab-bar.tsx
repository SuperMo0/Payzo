import { mergeProps } from "@base-ui/react/merge-props"
import { useRender } from "@base-ui/react/use-render"
import type { LucideIcon } from "lucide-react"
import type { ReactNode, Ref } from "react"
import { cn } from "./lib/cn.ts"

/** The app's main places, at the bottom of the screen, with Scan in its seat. Goes after `<main>` in the page. */
export const TabBar = ({
  label,
  children,
  ref,
}: {
  label: string
  children: ReactNode
  ref?: Ref<HTMLElement>
}) => (
  <nav ref={ref} aria-label={label} className="relative">
    <span
      aria-hidden
      className="absolute inset-0 rounded-t-bar border border-transparent bg-structure seat"
    />
    <ul className="relative mx-auto grid h-bar max-w-md auto-cols-fr grid-flow-col px-1 pb-[env(safe-area-inset-bottom)]">
      {children}
    </ul>
  </nav>
)

type TabProps = useRender.ComponentProps<"a"> & {
  icon: LucideIcon
  /** The place people come for most: the orange ball in the seat. It has to be in the middle. */
  main?: boolean
}

/** One place. Give it the router's link: `render={<Link to="/pay" />}`. */
export function Tab({
  icon: Icon,
  main = false,
  render,
  children,
  ...props
}: TabProps) {
  const link = useRender({
    render,
    defaultTagName: "a",
    props: mergeProps<"a">(
      {
        className: cn(
          "group relative flex h-full flex-col items-center justify-end gap-1 rounded-button pb-3 text-center text-tab text-on-structure-quiet aria-[current=page]:font-bold aria-[current=page]:text-on-structure",
          main
            ? "outline-none"
            : "bg-structure -outline-offset-4 outline-on-structure",
        ),
        children: (
          <>
            {main ? (
              // The ring of the keyboard's focus goes around the ball. Around the whole place it would cross the edge
              // of the bar, and no colour can be seen on both sides of that.
              <span
                data-ring
                className="seated flex items-center justify-center ball text-on-brand outline-offset-2 outline-paper transition-[scale] group-focus-visible:outline-2 group-active:scale-96"
              >
                <Icon aria-hidden className="size-7" />
              </span>
            ) : (
              <Icon aria-hidden />
            )}
            <span className="bg-structure">{children}</span>
          </>
        ),
      },
      props,
    ),
  })
  // The ground of a place stays below the edge of the bar. On some screens the two would end a pixel apart.
  return <li className={main ? undefined : "pt-1"}>{link}</li>
}
