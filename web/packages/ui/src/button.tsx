import { Button as ButtonPrimitive } from "@base-ui/react/button"
import { LoaderCircle, type LucideIcon } from "lucide-react"
import { cn } from "./lib/cn.ts"

const VARIANTS = {
  /** The one main action on a screen. */
  primary: "bg-brand text-on-brand",
  /** Stands out without being the signal, such as "Done". */
  strong: "bg-strong text-on-strong",
  secondary: "bg-control text-ink",
  ghost: "text-ink active:bg-control",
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
    "inline-flex items-center justify-center gap-2 rounded-button border border-transparent px-5 py-2 text-center font-bold transition-[scale,background-color] select-none active:not-data-disabled:scale-96 data-disabled:not-aria-busy:bg-surface data-disabled:not-aria-busy:text-muted [&_svg]:size-[1.25em] [&_svg]:shrink-0",
    wide
      ? "min-h-14.5 w-full text-md leading-tight"
      : "min-h-12 text-base leading-tight",
    VARIANTS[variant],
  )

type ButtonProps = ButtonPrimitive.Props &
  ButtonStyle & {
    /** The action is running: the button turns, and ignores another tap without losing the focus. */
    busy?: boolean
    /**
     * Something is still missing. The button looks switched off, and a press still reaches `onClick`, which then says what is
     * missing.
     */
    notYet?: boolean
  }

export function Button({
  variant,
  wide,
  busy = false,
  notYet = false,
  disabled = false,
  className,
  children,
  ...props
}: ButtonProps) {
  return (
    <ButtonPrimitive
      data-slot="button"
      className={cn(
        buttonStyle({ variant, wide }),
        notYet && "bg-surface text-muted",
        className,
      )}
      {...props}
      aria-disabled={notYet || undefined}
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

/** For a link that looks like an icon button. Give it an `aria-label`, and on a panel `bg-control`. */
export const iconButtonStyle = () =>
  cn(
    "inline-flex size-11.5 shrink-0 items-center justify-center rounded-tile border border-transparent bg-surface text-ink transition-[scale] active:not-data-disabled:scale-96 data-disabled:text-muted",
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
