import { useState } from "react"
import { Look } from "./look"
import { WhoseCode } from "./whose-code"
import "./scan-words"
import "../pay-words"

/** First the camera, and as soon as it has read a code of Payzo, whose that is. The code stays in the memory of this screen. */
export function Scanner() {
  const [code, setCode] = useState<string>()
  return code === undefined ? (
    <Look
      onCode={(code) => {
        setCode((before) => before ?? code) // the camera can see two at once
      }}
    />
  ) : (
    <WhoseCode
      code={code}
      onAgain={() => {
        setCode(undefined)
      }}
    />
  )
}
