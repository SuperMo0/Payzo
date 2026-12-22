import { Button as ButtonPrimitive } from "@base-ui/react/button"
import { cn } from "cn"
import { LoaderCircle, type LucideIcon } from "lucide-react"

const LOOKS = {
  /** The one main action on a screen. */
  primary: "bg-brand text-on-brand",
  secondary: "bg-control text-ink",
  ghost: "text-ink active:bg-surface-strong",
  /** Something that can't be undone. */
  destructive: "bg-danger text-on-danger",
}

type ButtonProps = ButtonPrimitive.Props & {
  look?: keyof typeof LOOKS
  /** As wide and tall as a screen's main action. */
  wide?: boolean
  /** The action is running: the button turns, and ignores another tap without losing the focus. */
  busy?: boolean
}

export function Button({
  look = "primary",
  wide = false,
  busy = false,
  className,
  children,
  ...props
}: ButtonProps) {
  return (
    <ButtonPrimitive
      data-slot="button"
      disabled={busy}
      focusableWhenDisabled={busy}
      aria-busy={busy || undefined}
      className={cn(
        "inline-flex items-center justify-center gap-2 rounded-full border border-transparent px-6 py-2 text-center text-base font-semibold transition-[scale,background-color] select-none active:not-data-disabled:scale-97 data-disabled:not-aria-busy:bg-surface-strong data-disabled:not-aria-busy:text-muted [&_svg]:size-5 [&_svg]:shrink-0",
        wide ? "min-h-14 w-full" : "min-h-12",
        LOOKS[look],
        className,
      )}
      {...props}
    >
      {busy ? (
        <LoaderCircle aria-hidden className="motion-safe:animate-spin" />
      ) : null}
      {children}
    </ButtonPrimitive>
  )
}

type IconButtonProps = Omit<ButtonPrimitive.Props, "children"> & {
  icon: LucideIcon
  /** What a screen reader says, since there is no text to read. */
  label: string
}

export function IconButton({
  icon: Icon,
  label,
  className,
  ...props
}: IconButtonProps) {
  return (
    <ButtonPrimitive
      data-slot="icon-button"
      aria-label={label}
      className={cn(
        "inline-flex size-11 shrink-0 items-center justify-center rounded-full border border-transparent bg-control text-ink transition-[scale] active:not-data-disabled:scale-97 data-disabled:text-muted",
        className,
      )}
      {...props}
    >
      <Icon aria-hidden className="size-5" />
    </ButtonPrimitive>
  )
}
