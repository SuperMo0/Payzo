import { Field as FieldPrimitive } from "@base-ui/react/field"
import { CircleAlert } from "lucide-react"
import type { ReactNode } from "react"
import { cn } from "./lib/cn.ts"

type FieldProps = FieldPrimitive.Control.Props & {
  label: ReactNode
  /** Says beforehand what is expected. An error takes its place. */
  hint?: ReactNode
  /** What is wrong and how to put it right, from the form's Zod schema. */
  error?: string
  /**
   * For phone numbers, codes and `@payzo` names: always read left to right, in Arabic too. People may
   * type them with Arabic digits, so its schema starts with `toWesternDigits`.
   */
  leftToRight?: boolean
}

/** A line to type in, with its label. Its text is 16 px, or an iPhone would zoom in on it. */
export function Field({
  label,
  hint,
  error,
  leftToRight = false,
  required,
  className,
  ...props
}: FieldProps) {
  return (
    <FieldPrimitive.Root invalid={!!error} className="flex flex-col gap-2">
      <FieldPrimitive.Label className="text-sm text-muted">
        {label}
      </FieldPrimitive.Label>
      <FieldPrimitive.Control
        dir={leftToRight ? "ltr" : undefined}
        // Only the form's schema says what is wrong. With `required` itself, Base UI would judge too, and
        // mark an empty field without a word.
        aria-required={required}
        className={cn(
          "min-h-15 w-full rounded-field border border-line-strong bg-control px-4 text-base transition-colors placeholder:text-muted focus-visible:border-ink focus-visible:outline-offset-0 disabled:opacity-60 data-invalid:border-danger",
          leftToRight && "bidi-override rtl:text-end",
          className,
        )}
        {...props}
      />
      <div aria-live="polite" className="min-h-lh text-sm">
        {error ? (
          <FieldPrimitive.Error match className="flex gap-1 text-danger">
            <CircleAlert aria-hidden className="mt-1 size-4 shrink-0" />
            {error}
          </FieldPrimitive.Error>
        ) : hint ? (
          <FieldPrimitive.Description className="text-muted">
            {hint}
          </FieldPrimitive.Description>
        ) : null}
      </div>
    </FieldPrimitive.Root>
  )
}
