import { recordError } from "@/shared/telemetry/record-error"
import type { ReaderAnswer } from "./qr-reader-answer"

export type Reader = {
  /** The texts of all QR codes in this picture. It takes the picture with it. Ask for one after the other. */
  read: (picture: ImageBitmap) => Promise<string[]>
}

/** The browser's own reader, in Chrome on Android. TypeScript doesn't know it, because Safari and Firefox don't have it. */
type BarcodeDetector = {
  detect: (picture: ImageBitmap) => Promise<{ rawValue: string }[]>
}
type WithDetector = {
  BarcodeDetector?: {
    new (options: { formats: string[] }): BarcodeDetector
    getSupportedFormats: () => Promise<string[]>
  }
}

/** Gets ready to read codes, until the signal ends it. The browser does it if it can, and otherwise a library that comes only then. */
export async function openReader(signal: AbortSignal): Promise<Reader> {
  const own = await ownDetector()
  signal.throwIfAborted()
  let library = own ? undefined : startLibrary(signal)
  await library?.isReady
  return {
    async read(picture) {
      if (own && !library) {
        try {
          const codes = await own.detect(picture)
          picture.close()
          return codes.map(({ rawValue }) => rawValue)
        } catch (error) {
          recordError(error)
          library = startLibrary(signal)
        }
      }
      await library!.isReady
      return library!.read(picture)
    },
  }
}

/** A phone without Google's services has the browser's reader, and it says that it can read nothing. */
async function ownDetector() {
  const { BarcodeDetector } = globalThis as WithDetector
  if (!BarcodeDetector) return undefined
  try {
    const formats = await BarcodeDetector.getSupportedFormats()
    return formats.includes("qr_code")
      ? new BarcodeDetector({ formats: ["qr_code"] })
      : undefined
  } catch (error) {
    recordError(error)
    return undefined
  }
}

/** On a very slow line it takes this long to arrive. After that something is wrong, and nobody should go on waiting. */
const LONGEST_WAIT_MS = 60_000
/** A large picture takes a slow phone a few seconds. */
const LONGEST_READ_MS = 20_000

/** The same as the browser's reader, in a worker of its own. */
function startLibrary(signal: AbortSignal) {
  const worker = new Worker(new URL("./qr-reader.ts", import.meta.url), {
    type: "module",
  })
  let answer: (texts: string[]) => void
  let fail: (error: Error) => void
  const next = (longest: number) =>
    new Promise<string[]>((resolve, reject) => {
      const tooLate = setTimeout(() => {
        reject(new Error("The reader for codes took too long"))
      }, longest)
      answer = (texts) => {
        clearTimeout(tooLate)
        resolve(texts)
      }
      fail = (error) => {
        clearTimeout(tooLate)
        reject(error)
      }
    })
  const isReady = next(LONGEST_WAIT_MS)
  worker.addEventListener("message", ({ data }: MessageEvent<ReaderAnswer>) => {
    if ("texts" in data) answer(data.texts)
    else fail(new Error(`The reader for codes failed: ${data.failed}`))
  })
  worker.addEventListener("error", () => {
    fail(new Error("The reader for codes didn't arrive"))
  })
  const stop = () => {
    worker.terminate()
    fail(signal.reason as Error)
  }
  signal.addEventListener("abort", stop, { once: true })
  if (signal.aborted) stop()
  return {
    isReady,
    read(picture: ImageBitmap) {
      signal.throwIfAborted() // nobody is there any more to answer
      const texts = next(LONGEST_READ_MS)
      worker.postMessage(picture, [picture])
      return texts
    },
  }
}
