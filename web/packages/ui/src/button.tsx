import { Button as ButtonPrimitive } from "@base-ui/react/button"
import { cn } from "cn"
import { LoaderCircle, type LucideIcon } from "lucide-react"

const VARIANTS = {
  /** The one main action on a screen. */
  primary: "bg-brand text-on-brand",
  secondary: "bg-control text-ink",
  ghost: "text-ink active:bg-surface-strong",
  /** Something that can't be undone. */
  destructive: "bg-danger-strong text-on-danger-strong",
}

type ButtonStyle = {
  variant?: keyof typeof VARIANTS
  /** As wide and tall as a screen's main action. */
  wide?: boolean
}

/** For a link that looks like a button: `<Link to="/" className={buttonStyle()}>`. */
export const buttonStyle = ({
  variant = "primary",
  wide = false,
}: ButtonStyle = {}) =>
  cn(
    "inline-flex items-center justify-center gap-2 rounded-full border border-transparent px-6 py-2 text-center font-heading text-base font-semibold transition-[scale,background-color] select-none active:not-data-disabled:scale-97 data-disabled:not-aria-busy:bg-surface-strong data-disabled:not-aria-busy:text-muted [&_svg]:size-[1.25em] [&_svg]:shrink-0",
    wide ? "min-h-14 w-full" : "min-h-12",
    VARIANTS[variant],
  )

type ButtonProps = ButtonPrimitive.Props &
  ButtonStyle & {
    /** The action is running: the button turns, and ignores another tap without losing the focus. */
    busy?: boolean
  }

export function Button({
  variant,
  wide,
  busy = false,
  disabled = false,
  className,
  children,
  ...props
}: ButtonProps) {
  return (
    <ButtonPrimitive
      data-slot="button"
      className={cn(buttonStyle({ variant, wide }), className)}
      {...props}
      disabled={busy || disabled}
      focusableWhenDisabled={busy}
      aria-busy={busy || undefined}
    >
      {busy ? (
        <LoaderCircle aria-hidden className="motion-safe:animate-spin" />
      ) : null}
      {children}
    </ButtonPrimitive>
  )
}

/** For a link that looks like an icon button. Give it an `aria-label`. */
export const iconButtonStyle = () =>
  cn(
    "inline-flex size-11 shrink-0 items-center justify-center rounded-full border border-transparent bg-control text-ink transition-[scale] active:not-data-disabled:scale-97 data-disabled:text-muted",
  )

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
      className={cn(iconButtonStyle(), className)}
      {...props}
    >
      <Icon aria-hidden className="size-5" />
    </ButtonPrimitive>
  )
}
