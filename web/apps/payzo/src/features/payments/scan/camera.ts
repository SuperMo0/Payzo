/*
 * The camera, only for the page that scans codes. Nothing else in the app may ask for it: lint refuses `getUserMedia` everywhere but here.
 * It is on until the signal ends it, and whoever leaves the page, locks the phone or looks at another app gives that signal.
 */

/** What a person can do about it is different for each of these. */
type CameraProblem = "notAllowed" | "notThere"

/** There is no camera to have: nobody has allowed it, the phone has none, or something else has it. */
export class CameraError extends Error {
  readonly problem: CameraProblem

  constructor(cause?: unknown) {
    super("There is no camera", { cause })
    this.name = "CameraError"
    this.problem =
      cause instanceof DOMException &&
      ["NotAllowedError", "SecurityError"].includes(cause.name)
        ? "notAllowed"
        : "notThere"
  }
}

/**
 * Turns on the camera at the back, and shows in this element what it sees. The first time, the browser asks the person. `onLost` hears when
 * something takes the camera away while it is on, such as a call.
 */
export async function openCamera(
  video: HTMLVideoElement,
  signal: AbortSignal,
  onLost: (error: CameraError) => void,
) {
  try {
    // eslint-disable-next-line no-restricted-properties -- this is the one place
    const camera = await navigator.mediaDevices.getUserMedia({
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
        onLost(new CameraError())
      })
    video.srcObject = camera
    await video.play()
  } catch (error) {
    // Also where a browser has no `mediaDevices` at all, although the types say that every one has.
    throw new CameraError(error)
  }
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
