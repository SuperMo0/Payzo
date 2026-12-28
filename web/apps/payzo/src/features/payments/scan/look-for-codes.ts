import { recordError } from "@/shared/telemetry/record-error"
import { CameraError, openCamera, takePicture } from "./camera"
import { openReader } from "./reader"

/** So that a phone has something left for the picture on the screen. */
const PAUSE_MS = 120

/** While the camera is getting ready, there can be a moment without a picture. More of these in a row than this aren't that. */
const MOST_WITHOUT_PICTURE = 25

/**
 * Turns the camera on and says each time when there is a code in front of it, until the signal ends it. It ends by itself only with an
 * error, and then the camera is off too.
 */
export async function lookForCodes(
  video: HTMLVideoElement,
  signal: AbortSignal,
  {
    onStep,
    onRead,
  }: {
    /** First the camera is on, and then also what reads the codes is there. */
    onStep: (step: "on" | "ready") => void
    onRead: (texts: string[]) => void
  },
) {
  const ending = new AbortController()
  const end = AbortSignal.any([signal, ending.signal])
  let lost: CameraError | undefined
  try {
    const [reader] = await Promise.all([
      openReader(end),
      openCamera(video, end, (error) => {
        lost = error
        ending.abort(error)
      }).then(() => {
        onStep("on")
      }),
    ])
    onStep("ready")
    let withoutPicture = 0
    for (;;) {
      end.throwIfAborted()
      const picture = await takePicture(video).catch((error: unknown) => {
        if (++withoutPicture > MOST_WITHOUT_PICTURE)
          throw new CameraError(error)
        return undefined
      })
      if (picture) {
        withoutPicture = 0
        const texts = await reader.read(picture)
        end.throwIfAborted()
        if (texts.length > 0) onRead(texts)
      }
      await new Promise((resolve) => setTimeout(resolve, PAUSE_MS))
    }
  } catch (error) {
    throw lost ?? error
  } finally {
    ending.abort()
  }
}

/** The texts of the codes in a picture from the phone. It stays there. Undefined if the phone can do nothing with the picture. */
export async function readPicture(file: File, signal: AbortSignal) {
  const ending = new AbortController()
  try {
    const picture = await openPicture(file).catch(() => undefined)
    if (!picture) return undefined
    const reader = await openReader(AbortSignal.any([signal, ending.signal]))
    return await reader.read(picture).catch((error: unknown) => {
      signal.throwIfAborted()
      recordError(error)
      return undefined // the reader is there, so it is the picture
    })
  } finally {
    ending.abort()
  }
}

/** In pixels. A photograph can have many more, which help no reader, and which an older iPhone refuses to give it. */
const LONGEST_SIDE = 3_000

async function openPicture(file: File) {
  const picture = await createImageBitmap(file)
  const scale = LONGEST_SIDE / Math.max(picture.width, picture.height)
  if (scale >= 1) return picture
  try {
    return await createImageBitmap(picture, {
      resizeWidth: Math.round(picture.width * scale),
      resizeHeight: Math.round(picture.height * scale),
      resizeQuality: "high",
    })
  } finally {
    picture.close()
  }
}
