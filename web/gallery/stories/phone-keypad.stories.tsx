import { Keypad } from "@payzo/ui/keypad"
import { useLook } from "@payzo/ui/lib/look"
import { typedPhone, typedPhoneText } from "@payzo/ui/lib/typed-phone"
import { ClipboardPaste } from "lucide-react"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Phone keypad" }

/** The number of somebody else, with a dot for each digit that is missing. The key in the corner pastes one. */
export const SomebodyElse = () => {
  const look = useLook()
  const [phone, setPhone] = useState("0944")
  const words = useWords({
    ar: { label: "رقم الهاتف", paste: "لصق", hint: "رقم سوري يبدأ بـ 09" },
    en: { label: "Phone number", paste: "Paste", hint: "It begins with 09" },
  })
  return (
    <div className="flex min-h-dvh flex-col p-3">
      <Keypad
        autoFocus
        label={words.label}
        hint={words.hint}
        onKey={(key) => {
          setPhone(
            key === "delete"
              ? phone.slice(0, -1)
              : (typedPhone(phone + key) ?? phone),
          )
        }}
        extraKey={{
          icon: ClipboardPaste,
          label: words.paste,
          onPress: () => {
            setPhone(typedPhone("+963 933 123 456")!)
          },
        }}
      >
        <h1 className="mb-3 text-lg">{words.label}</h1>
        <output dir="ltr" className="@container w-full text-phone font-bold">
          {typedPhoneText(phone, look)}
        </output>
      </Keypad>
    </div>
  )
}
