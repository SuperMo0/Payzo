import { createHash } from "node:crypto"
import {
  createServer,
  type IncomingMessage,
  type ServerResponse,
} from "node:http"
import type { AddressInfo } from "node:net"
import { type Page, test as base } from "@playwright/test"

/** In the next release, the tab "Me" has another name. */
export const OLD_NAME = "ملفي"
export const NEW_NAME = "حسابي"

type Answer = { status: number; headers: Headers; body: Buffer }

/**
 * Stands in front of the real stack under test, as a phone company and a new release would: it can be
 * unreachable or slow, and it can publish a next release, whose files all have new names.
 */
export class ReleaseServer {
  /** Every address that was asked for, in order. */
  readonly asked: string[] = []
  /** `next` is a finished release. During `halfway`, the page is still the old one. */
  release: "first" | "halfway" | "next" = "first"
  reachable = true
  /** Whether the answers to these addresses are held back. */
  held: ((path: string) => boolean) | undefined
  /** What the API answers instead of its own words. */
  message: string | undefined

  private readonly stack: string
  private readonly server = createServer((request, response) => {
    void this.answer(request, response)
  })
  private readonly waiting: (() => void)[] = []

  private constructor(stack: string) {
    this.stack = stack
  }

  static async start(stack: string) {
    const it = new ReleaseServer(stack)
    await new Promise<void>((ready) =>
      it.server.listen(0, "127.0.0.1", () => {
        ready()
      }),
    )
    return it
  }

  get url() {
    const { port } = this.server.address() as AddressInfo
    return `http://127.0.0.1:${port}`
  }

  /** Sends the answers that were held back, and holds back no more. */
  letGo() {
    this.held = undefined
    for (const go of this.waiting.splice(0)) go()
  }

  stop() {
    this.letGo()
    this.server.closeAllConnections()
    this.server.close()
  }

  private async answer(request: IncomingMessage, response: ServerResponse) {
    const path = new URL(request.url!, this.url).pathname
    this.asked.push(path)
    if (!this.reachable) {
      request.socket.destroy()
      return
    }
    if (this.held?.(path))
      await new Promise<void>((go) => this.waiting.push(go))

    const { status, headers, body } = await this.file(path, request)
    // A browser may forget such a file at any time, so no test counts on what it remembers.
    if (path.startsWith("/assets/")) headers.set("cache-control", "no-store")
    response.writeHead(status, Object.fromEntries(headers))
    response.end(request.method === "HEAD" ? undefined : body)
  }

  private async file(path: string, request: IncomingMessage): Promise<Answer> {
    if (path === "/api/v1/welcome" && this.message) {
      const answer = await this.fetch(path)
      return {
        ...answer,
        body: Buffer.from(JSON.stringify({ message: this.message })),
      }
    }
    if (request.method === "POST" || path.startsWith("/api/"))
      return this.fetch(path, request)

    const isNext =
      this.release === "next" ||
      (this.release === "halfway" && path !== "/" && path !== "/index.html")
    if (!isNext) return this.fetch(path, request)

    // The old files are gone, and the new ones have other names.
    if (path.startsWith("/assets/") && !NEW_FILE.test(path))
      return this.fetch("/assets/gone.js")
    const answer = await this.fetch(path.replace(NEW_FILE, "$1"))
    if (!/html|javascript|css/.test(answer.headers.get("content-type") ?? ""))
      return answer
    const text = next(answer.body.toString())
    return {
      ...answer,
      body: Buffer.from(path === "/sw.js" ? await this.nextList(text) : text),
    }
  }

  /** The service worker of the next release knows its page by its fingerprint. */
  private async nextList(worker: string) {
    const page = next((await this.fetch("/")).body.toString())
    const hash = createHash("sha256").update(page).digest("base64")
    return worker
      .replace(/"id":"(\w+)"/, '"id":"$1-next"')
      .replace(/"page":"[^"]+"/, `"page":"sha256-${hash}"`)
  }

  private async fetch(path: string, request?: IncomingMessage) {
    const chunks: Buffer[] = []
    if (request?.method === "POST")
      for await (const chunk of request) chunks.push(chunk as Buffer)
    const answer = await fetch(this.stack + path, {
      method: request?.method === "POST" ? "POST" : "GET",
      headers: {
        "accept-encoding": "identity",
        "accept-language": request?.headers["accept-language"] ?? "ar",
        "content-type": request?.headers["content-type"] ?? "text/plain",
      },
      body: chunks.length > 0 ? Buffer.concat(chunks) : undefined,
    })
    const headers = new Headers(answer.headers)
    for (const name of ["content-length", "transfer-encoding", "connection"])
      headers.delete(name)
    return {
      status: answer.status,
      headers,
      body: Buffer.from(await answer.arrayBuffer()),
    }
  }
}

const NEW_FILE = /-next(\.\w+)$/

const next = (text: string) =>
  text
    .replaceAll(/([\w-]+-[\w-]{8})\.(js|css|woff2)\b/g, "$1-next.$2")
    .replaceAll(OLD_NAME, NEW_NAME)

/** Tests with a server of their own, whose app starts with nothing on the phone. */
export const test = base.extend<{ server: ReleaseServer }>({
  server: async ({ baseURL }, use) => {
    const server = await ReleaseServer.start(baseURL!)
    await use(server)
    server.stop()
  },
})

/** Opens the app and waits until the phone has kept all of its files. */
export async function openAndKeep(page: Page, address: string) {
  await page.goto(address)
  await page.getByRole("heading", { level: 1 }).waitFor()
  await page.waitForFunction(() => navigator.serviceWorker.controller !== null)
}
