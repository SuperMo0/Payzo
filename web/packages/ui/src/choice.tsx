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
      <legend className="mb-2 font-bold">{label}</legend>
      <div className="grid grid-cols-[repeat(auto-fit,minmax(4.5em,1fr))] gap-1 rounded-field bg-control p-1">
        {options.map((option) => (
          <label
            key={option.value}
            className="relative flex min-h-11 items-center justify-center rounded-inner px-1 text-center leading-tight font-bold outline-ink transition-colors has-checked:bg-strong has-checked:text-on-strong has-checked:outline-1 not-has-focus-visible:has-checked:outline-transparent has-focus-visible:outline-2 has-focus-visible:outline-offset-2"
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
