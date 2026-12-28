import { writeFileSync } from "node:fs"
import { expect, type Page } from "@playwright/test"
import jsQR from "jsqr"
import { PNG } from "pngjs"
import { FREE, qrSquares } from "../packages/ui/src/lib/qr-squares.ts"

// QR codes in browser tests: reading them from a picture, making some, and what a camera sees.

/** What every code of Payzo has in it, and how it begins. */
export const PAYZO_CODE =
  /^000201010211266200327efcdaee36324305b71a3990ab0278200122[\w-]{22}5204000053037605802SY5905Payzo6002SY6304[0-9A-F]{4}$/

/** The same format, and another payment service: EMVCo's own example, in "Merchant-Presented Mode" 1.1, annex B. */
export const OTHER_SERVICE =
  "00020101021229300012D156000000000510A93FO3230Q31280012D15600000001030812345678520441115802CN5914BEST TRANSPORT6007BEIJING64200002ZH0104最佳运输0202北京540523.7253031565502016233030412340603***0708A60086670902ME91320016A0112233449988770708123456786304A13A"

/** The code of somebody, as the server gives it to their app. */
export async function codeOf(page: Page) {
  const answer = await page.request.post("/api/v1/qr-code")
  await expect(answer).toBeOK()
  return ((await answer.json()) as { text: string }).text
}

/** Reads the code in a picture. This is another reader than the app's: jsQR, which has nothing in common with ZXing. */
export function readCode(picture: Buffer) {
  const { data, width, height } = PNG.sync.read(picture)
  return jsQR(new Uint8ClampedArray(data), width, height)?.data
}

/** A picture of a code with this text, black on white. */
export function drawCode(text: string, square = 8) {
  const { size, path } = qrSquares(text)
  const side = (size + 2 * FREE) * square
  const png = new PNG({ width: side, height: side })
  png.data.fill(255)
  // Such as "M3 0h2v1H3z": two dark squares from the third on, in the first row.
  for (const [, x, y, count] of path.matchAll(/M(\d+) (\d+)h(\d+)/g))
    for (let row = 0; row < square; row++) {
      const from = ((Number(y) + FREE) * square + row) * side
      const start = from + (Number(x) + FREE) * square
      for (let i = start; i < start + Number(count) * square; i++)
        png.data.fill(0, i * 4, i * 4 + 3)
    }
  return PNG.sync.write(png)
}

/** Codes of these texts in one picture, one below the other and beside it. */
export function drawCodes(...texts: string[]) {
  const codes = texts.map((text) => PNG.sync.read(drawCode(text)))
  const side = Math.max(...codes.map(({ width }) => width))
  const png = new PNG({
    width: side * codes.length,
    height: side * codes.length,
  })
  png.data.fill(255)
  for (const [i, one] of codes.entries()) {
    const at = i * side
    PNG.bitblt(one, png, 0, 0, one.width, one.height, at, at)
  }
  return PNG.sync.write(png)
}

/** A picture of something else: a white wall. */
export const NO_CODE = (() => {
  const png = new PNG({ width: 400, height: 300 })
  png.data.fill(255)
  return PNG.sync.write(png)
})()

/** What a phone sees when somebody holds it not quite straight, in poor light: this much of a picture's darkness, turned by some degrees. */
function photograph(
  picture: Buffer,
  { width, height }: { width: number; height: number },
) {
  const { data, width: w, height: h } = PNG.sync.read(picture)
  const angle = (6 * Math.PI) / 180
  const [cos, sin] = [Math.cos(angle), Math.sin(angle)]
  const scale = Math.max(w, h) / (height * 0.72)
  const grey = Buffer.alloc(width * height, 0x70) // the wall behind it
  for (let y = 0; y < height; y++)
    for (let x = 0; x < width; x++) {
      const [fromX, fromY] = [x - width / 2, y - height / 2]
      const px = Math.round((fromX * cos + fromY * sin) * scale + w / 2)
      const py = Math.round((fromY * cos - fromX * sin) * scale + h / 2)
      if (px < 0 || py < 0 || px >= w || py >= h) continue
      const at = (py * w + px) * 4
      const light = (data[at]! + data[at + 1]! + data[at + 2]!) / 3
      grey[y * width + x] = 60 + light * 0.55
    }
  return grey
}

const FILM = { width: 640, height: 480 }
const HEAD = `YUV4MPEG2 W${FILM.width} H${FILM.height} F10:1 Ip A1:1 C420jpeg\n`

/**
 * Writes a film for Chromium's own false camera (`--use-file-for-fake-video-capture`), which plays it again and again: first only a wall, and
 * then this picture in front of it.
 */
export function writeFilm(file: string, picture: Buffer) {
  const size = FILM.width * FILM.height
  const noColour = Buffer.alloc(size / 2, 0x80)
  const wall = Buffer.alloc(size, 0x70)
  const code = photograph(picture, FILM)
  const frames = [
    ...Array<Buffer>(8).fill(wall),
    ...Array<Buffer>(12).fill(code),
  ]
  writeFileSync(
    file,
    Buffer.concat([
      Buffer.from(HEAD),
      ...frames.flatMap((light) => [Buffer.from("FRAME\n"), light, noColour]),
    ]),
  )
}

/** What a test says to the camera that it plays (`playCamera`). */
type PlayedCamera = {
  /** Everything that the app has asked for. */
  asked: MediaStreamConstraints[]
  tracks: MediaStreamTrack[]
  /** The name of the browser's error, if there is no camera to have. */
  refuses?: string
  /** Until then the browser waits for the person's answer. */
  waits?: Promise<void>
  answer?: () => void
  sees: (picture: string | undefined) => Promise<void>
  end: () => void
}
type WithCamera = { camera: PlayedCamera }

/** Runs in the page. A canvas stands in for the camera, so its picture is a real film with real tracks. */
function playInPage({ refuses, waits }: { refuses?: string; waits: boolean }) {
  const canvas = document.createElement("canvas")
  canvas.width = canvas.height = 720
  const context = canvas.getContext("2d")!
  let shown: HTMLImageElement | undefined
  const draw = () => {
    context.fillStyle = "#707070"
    context.fillRect(0, 0, 720, 720)
    if (shown) context.drawImage(shown, 100, 100, 520, 520)
  }
  setInterval(draw, 50)
  const camera: PlayedCamera = {
    asked: [],
    tracks: [],
    refuses,
    async sees(picture) {
      if (picture) {
        const image = new Image()
        image.src = picture
        await image.decode()
        shown = image
      } else shown = undefined
      draw()
    },
    end() {
      for (const track of camera.tracks) {
        track.stop()
        track.dispatchEvent(new Event("ended")) // the browser says it only if somebody else has stopped it
      }
    },
  }
  if (waits)
    camera.waits = new Promise((answer) => {
      camera.answer = answer
    })
  Object.assign(window, { camera })
  navigator.mediaDevices.getUserMedia = async (wants = {}) => {
    camera.asked.push(wants)
    await camera.waits
    if (camera.refuses) throw new DOMException("Played", camera.refuses)
    const film = canvas.captureStream(15)
    camera.tracks.push(...film.getTracks())
    return film
  }
}

/** From the next page on, this browser has a camera that the test plays. Call it before the app is open. */
export async function playCamera(
  page: Page,
  { refuses, waits = false }: { refuses?: string; waits?: boolean } = {},
) {
  await page.addInitScript(playInPage, { refuses, waits })
  return {
    /** Somebody holds this in front of it, or nothing. */
    sees: (picture?: Buffer) =>
      page.evaluate(
        (picture) => (window as unknown as WithCamera).camera.sees(picture),
        picture && `data:image/png;base64,${picture.toString("base64")}`,
      ),
    /** The person allows it. */
    answer: () =>
      page.evaluate(() => {
        ;(window as unknown as WithCamera).camera.answer!()
      }),
    /** From now on the browser has none, or only this error. */
    refuse: (refuses?: string) =>
      page.evaluate((refuses) => {
        ;(window as unknown as WithCamera).camera.refuses = refuses
      }, refuses),
    /** Something else takes it away. */
    end: () =>
      page.evaluate(() => {
        ;(window as unknown as WithCamera).camera.end()
      }),
    asked: () =>
      page.evaluate(() => (window as unknown as WithCamera).camera.asked),
    /** Whether its light is on: any part of any film is still running. */
    isOn: () =>
      page.evaluate(() =>
        (window as unknown as WithCamera).camera.tracks.some(
          ({ readyState }) => readyState === "live",
        ),
      ),
  }
}
