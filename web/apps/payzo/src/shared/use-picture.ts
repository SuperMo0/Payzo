import { useEffect, useEffectEvent, useRef, useState } from "react"
import { recordError } from "@/shared/telemetry/record-error"
import { sharePicture } from "./picture"

/**
 * A picture that somebody can share. It is drawn as soon as its place is there, and not only on a tap: a browser lets a page share only for
 * a moment after one. Whoever taps before it is ready waits for it.
 * @param of What it shows. If that changes, it is drawn again.
 */
export function usePicture(draw: () => Promise<File>, of?: string) {
  const [isBusy, setBusy] = useState(false)
  const [hasFailed, setFailed] = useState(false)
  const file = useRef<Promise<File>>(undefined)

  const prepare = () => {
    const picture = draw()
    picture.catch(() => {
      file.current = undefined // the next tap draws it again
    })
    return (file.current = picture)
  }
  const fail = (error: unknown) => {
    recordError(error)
    setFailed(true)
  }
  const drawFirst = useEffectEvent(() => prepare().catch(fail))
  useEffect(() => void drawFirst(), [of])

  const share = async () => {
    setFailed(false)
    setBusy(true)
    try {
      const picture = await (file.current ?? prepare()).finally(() => {
        setBusy(false)
      })
      await sharePicture(picture)
    } catch (error) {
      fail(error)
    }
  }
  return { share, isBusy, hasFailed }
}
