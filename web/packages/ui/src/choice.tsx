import { type ReactNode, useId } from "react"

type ChoiceProps<Value extends string> = {
  label: ReactNode
  /** Two or three, each a word or two. The first is what most people want. */
  options: readonly { value: Value; label: ReactNode }[]
  value: Value
  onValueChange: (value: Value) => void
}

/** Picks one of a few options that are all in sight. */
export function Choice<Value extends string>({
  label,
  options,
  value,
  onValueChange,
}: ChoiceProps<Value>) {
  const name = useId()
  return (
    <fieldset>
      <legend className="mb-2 text-sm font-semibold">{label}</legend>
      <div className="grid auto-cols-fr grid-flow-col gap-1 rounded-md bg-surface p-1">
        {options.map((option) => (
          <label
            key={option.value}
            className="relative flex min-h-11 items-center justify-center rounded-sm px-1 text-center text-sm outline-ink transition-colors has-checked:bg-raised has-checked:font-semibold has-checked:shadow-raised has-checked:outline-1 not-has-focus-visible:has-checked:outline-transparent has-focus-visible:outline-2"
          >
            {/* As large as the option, for people who feel their way with a screen reader. */}
            <input
              type="radio"
              name={name}
              className="absolute inset-0 opacity-0"
              value={option.value}
              checked={option.value === value}
              onChange={() => {
                onValueChange(option.value)
              }}
            />
            {option.label}
          </label>
        ))}
      </div>
    </fieldset>
  )
}
