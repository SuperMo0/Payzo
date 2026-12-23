import { createHash } from "node:crypto"
import {
  createServer,
  type IncomingMessage,
  type ServerResponse,
} from "node:http"
import type { AddressInfo } from "node:net"
import type { Page } from "@playwright/test"
import { test as base } from "./customer.ts"

/** What each release calls the tab "Me". Only the first one is real: see `renamed`. */
export const RELEASES = { first: "ملفي", next: "حسابي", third: "صفحتي" }

type Answer = { status: number; headers: Headers; body: Buffer }

/** Files that stay the same in every release, as most do: other people's code, and the fonts. */
const UNCHANGED = /^(packages|rolldown-runtime)-|\.woff2$/

/**
 * Stands in front of the real stack under test, as a phone company and a new release would: it can be
 * unreachable, slow or in trouble, and it can publish other releases, whose files have new names.
 */
export class ReleaseServer {
  /** Every address that was asked for, in order. */
  readonly asked: string[] = []
  release: keyof typeof RELEASES = "first"
  /** The new files are there, but the page is still the one of the first release. */
  halfway = false
  /** The app of this release fails as soon as it starts. */
  broken: keyof typeof RELEASES | undefined
  reachable = true
  /** Every answer is an error, as while Payzo's own server is down. */
  inTrouble = false
  /** Added to the service worker, to change the browser around it. */
  aroundWorker = ""
  /** The next request to this address gets through to Payzo, and then the connection breaks before the answer is here. */
  losesAnswerOf: string | undefined
  /** Whether the answers to these addresses are held back. */
  held: ((path: string) => boolean) | undefined
  /** Addresses that send the browser on to another one. */
  sendsOn: Record<string, string> = {}
  /** What the API answers instead of its own words. */
  message: string | undefined

  private readonly stack: string
  private readonly server = createServer((request, response) => {
    void this.answer(request, response)
  })
  private readonly waiting: ((arrives: boolean) => void)[] = []

  private constructor(stack: string) {
    this.stack = stack
    // When a connection breaks that was used before, a browser sends the request again by itself. So here
    // each request has its own, and the app hears of every break.
    this.server.maxRequestsPerSocket = 1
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
    return `http://localhost:${port}` // like the stack, so the customer is signed in here too
  }

  /** Holds back the next answer to this address, and no other. */
  holdNext(address: string) {
    this.held = (path) => {
      if (path !== address) return false
      this.held = undefined
      return true
    }
  }

  /** How many answers are held back now. */
  get holding() {
    return this.waiting.length
  }

  /** Sends the answers that were held back, and holds back no more. */
  letGo() {
    this.endWaiting(true)
  }

  /** The connections break before the answers that were held back arrive. Holds back no more. */
  breakOff() {
    this.endWaiting(false)
  }

  private endWaiting(arrives: boolean) {
    this.held = undefined
    for (const go of this.waiting.splice(0)) go(arrives)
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
    if (this.held?.(path)) {
      const arrives = await new Promise<boolean>((go) => this.waiting.push(go))
      if (!arrives) {
        request.socket.destroy()
        return
      }
    }

    const { status, headers, body } = this.inTrouble
      ? { status: 503, headers: new Headers(), body: "" }
      : await this.file(path, request)
    if (path === this.losesAnswerOf) {
      this.losesAnswerOf = undefined
      request.socket.destroy()
      return
    }
    // A browser may forget such a file at any time, so no test counts on what it remembers.
    if (path.startsWith("/assets/")) headers.set("cache-control", "no-store")
    response.writeHead(status, [...headers].flat()) // each cookie on a line of its own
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
    const location = this.sendsOn[path]
    if (location)
      return {
        status: 302,
        headers: new Headers({ location }),
        body: Buffer.alloc(0),
      }
    if (UNCHANGED.test(path.replace("/assets/", ""))) return this.fetch(path)

    // Only the files of the release that is out now are there.
    const { release } = this
    const [, name = "first"] = /-(next|third)\.\w+$/.exec(path) ?? []
    if (path.startsWith("/assets/") && name !== release)
      return this.fetch("/assets/gone.js")
    const answer = await this.fetch(path.replace(`-${name}.`, "."))
    if (!/html|javascript|css/.test(answer.headers.get("content-type") ?? ""))
      return answer

    let text = answer.body.toString()
    const isPage = answer.headers.get("content-type")!.includes("html")
    if (release !== "first" && !(isPage && this.halfway))
      text = renamed(text, release)
    if (path === "/sw.js") {
      const page = renamed((await this.fetch("/")).body.toString(), release)
      text = this.aroundWorker + withPage(text, page)
    }
    if (release === this.broken && /\/index-.*\.js$/.test(path))
      text = `throw new Error("a broken release");${text}`
    return { ...answer, body: Buffer.from(text) }
  }

  private async fetch(path: string, request?: IncomingMessage) {
    const chunks: Buffer[] = []
    if (request && request.method !== "GET")
      for await (const chunk of request) chunks.push(chunk as Buffer)
    const headersSent = new Headers({ "accept-encoding": "identity" })
    for (const name of [
      "accept-language",
      "content-type",
      "idempotency-key",
      "cookie",
      "sec-fetch-site", // the server refuses changes that another site asks for
    ])
      if (request?.headers[name])
        headersSent.set(name, String(request.headers[name]))
    const answer = await fetch(this.stack + path, {
      method: request?.method ?? "GET",
      headers: headersSent,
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

/** What this file of the first release looks like in another one, with the new names in it. */
const renamed = (text: string, release: keyof typeof RELEASES) =>
  release === "first"
    ? text
    : text
        .replaceAll(
          /([\w-]+-[\w-]{8})\.(js|css|woff2)\b/g,
          (name, stem, type) =>
            UNCHANGED.test(name) ? name : `${stem}-${release}.${type}`,
        )
        .replace(/\w+(?=","url":"index\.html")/, `$&-${release}`)
        .replaceAll(RELEASES.first, RELEASES[release])

/** The service worker knows its page by its fingerprint. */
const withPage = (worker: string, page: string) =>
  worker.replace(
    /"integrity":"[^"]+"/,
    `"integrity":"sha256-${createHash("sha256").update(page).digest("base64")}"`,
  )

/** Tests with a server of their own. Its app starts with nothing on the phone but a session. */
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
