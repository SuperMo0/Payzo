import { Form as FormPrimitive } from "@base-ui/react/form"
import { cn } from "./lib/cn.ts"

/**
 * A few fields and the button that sends them. `errors` says what is wrong with each field, by its
 * `name`, and the first of them gets the focus. Until that field changes, the form isn't sent again, so
 * this isn't the place for a lost connection or anything else that the same answers can get past.
 */
export const Form = <Values extends Record<string, unknown>>({
  className,
  ...props
}: FormPrimitive.Props<Values>) => (
  <FormPrimitive<Values>
    className={cn("flex flex-col gap-3", className)}
    {...props}
  />
)
