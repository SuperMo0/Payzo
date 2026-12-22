import { Button as ButtonPrimitive } from "@base-ui/react/button"
import { cn } from "cn"

/** The main action on a screen. Its clear border shows when the phone is set to high contrast. */
export function Button({ className, ...props }: ButtonPrimitive.Props) {
  return (
    <ButtonPrimitive
      data-slot="button"
      className={cn(
        "inline-flex min-h-12 items-center justify-center rounded-xl border border-transparent bg-primary px-6 py-2 text-base font-semibold text-primary-foreground select-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring aria-disabled:opacity-60",
        className,
      )}
      {...props}
    />
  )
}
