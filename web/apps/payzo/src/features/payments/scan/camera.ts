/*
 * The camera, only for the page that scans codes. Nothing else in the app may ask for it: lint refuses `getUserMedia` everywhere but here.
 * It is on until the signal ends it, and whoever leaves the page, locks the phone or looks at another app gives that signal.
 */

/** Something took the camera away while it was on, such as a call. */
export class CameraLostError extends Error {
  constructor() {
    super("The camera is gone")
    this.name = "CameraLostError"
  }
}

/** Turns on the camera at the back, and shows in this element what it sees. The first time, the browser asks the person. */
export async function openCamera(
  video: HTMLVideoElement,
  signal: AbortSignal,
  onLost: (error: CameraLostError) => void,
) {
  // Not in every browser, although the types say so.
  const { mediaDevices } = navigator as Partial<Navigator>
  if (!mediaDevices) throw new DOMException("No camera", "NotFoundError")
  // eslint-disable-next-line no-restricted-properties -- this is the one place
  const camera = await mediaDevices.getUserMedia({
    audio: false,
    video: {
      facingMode: { ideal: "environment" },
      width: { ideal: 1280 },
      height: { ideal: 720 },
    },
  })
  const turnOff = () => {
    for (const track of camera.getTracks()) track.stop()
    video.srcObject = null
  }
  // They can have left while the browser asked them. Then its light goes out before they see it.
  if (signal.aborted) turnOff()
  signal.throwIfAborted()
  signal.addEventListener("abort", turnOff, { once: true })
  for (const track of camera.getTracks())
    track.addEventListener("ended", () => {
      onLost(new CameraLostError())
    })
  video.srcObject = camera
  await video.play()
}

/** What the camera sees now, as far as it is on the screen: the square in the middle. */
export function takePicture(video: HTMLVideoElement) {
  const { videoWidth: width, videoHeight: height } = video
  const side = Math.min(width, height)
  return createImageBitmap(
    video,
    (width - side) / 2,
    (height - side) / 2,
    side,
    side,
  )
}

/** What a person can do about it is different for each of these. */
export type CameraProblem = "notAllowed" | "notThere"

/** Undefined if the camera isn't what went wrong. */
export function cameraProblemOf(error: unknown): CameraProblem | undefined {
  if (error instanceof CameraLostError) return "notThere"
  if (!(error instanceof DOMException)) return undefined
  switch (error.name) {
    case "NotAllowedError":
    case "SecurityError":
      return "notAllowed"
    case "NotFoundError":
    case "NotReadableError":
    case "OverconstrainedError":
    case "AbortError":
      return "notThere"
    default:
      return undefined
  }
}
