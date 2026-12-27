import { BarcodeDetector, prepareZXingModule } from "barcode-detector/ponyfill"
import file from "zxing-wasm/reader/zxing_reader.wasm?url"
import type { ReaderAnswer } from "./code-reader-answer"

/*
 * Reads QR codes for browsers that can't do it themselves, such as Safari. It is a worker, because WebAssembly needs a permission that
 * the app itself doesn't have: `web/Caddyfile` gives it to this file alone. All that comes in here are pictures, and all that goes out are
 * the texts in them.
 */

declare const self: DedicatedWorkerGlobalScope

const say = (answer: ReaderAnswer) => {
  self.postMessage(answer)
}
const fail = (error: unknown) => {
  say({ failed: error instanceof Error ? error.name : "unknown" })
}

// By itself the library would fetch its other half from a public address.
prepareZXingModule({
  overrides: { locateFile: () => file },
  fireImmediately: true,
}).then(() => {
  say({ texts: [] })
}, fail)

const detector = new BarcodeDetector({ formats: ["qr_code"] })

self.addEventListener("message", ({ data }: MessageEvent<ImageBitmap>) => {
  detector
    .detect(data)
    .then((codes) => {
      say({ texts: codes.map(({ rawValue }) => rawValue) })
    }, fail)
    .finally(() => {
      data.close()
    })
})
