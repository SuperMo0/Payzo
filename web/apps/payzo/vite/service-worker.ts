import { createHash } from "node:crypto"
import { readFile } from "node:fs/promises"
import { resolve } from "node:path"
import { build, type Plugin, type Rolldown } from "vite"

const app = resolve(import.meta.dirname, "..")

/** Everything a screen can need. The icons are for the phone, which fetches them by itself. */
const NEEDED = /\.(js|css|woff2)$/

const hash = (content: string | Uint8Array, form: "hex" | "base64") =>
  createHash("sha256").update(content).digest(form)

/**
 * Adds `sw.js` to the built app: src/service-worker, with the list of the files it keeps. It isn't
 * there with `pnpm dev`, where it would only show old code.
 */
export const serviceWorker = (): Plugin => ({
  name: "payzo-service-worker",
  apply: "build",
  enforce: "post",
  generateBundle: {
    order: "post", // the page is finished
    async handler(_, bundle) {
      const code = await workerCode()
      const page = bundle["index.html"]
      if (page?.type !== "asset") throw new Error("The app has no page")
      const files = Object.keys(bundle)
        .filter((name) => NEEDED.test(name))
        .map((name) => `/${name}`)
        .sort()
      // The browser keeps the page together with its rules, so new rules are a new release too.
      const rules = await readFile(resolve(app, "../../Caddyfile"))
      const release = {
        id: hash(
          [code, page.source, files, rules].map(String).join("\n"),
          "hex",
        ).slice(0, 12),
        page: `sha256-${hash(page.source, "base64")}`,
        files,
      }
      this.emitFile({
        type: "asset",
        fileName: "sw.js",
        source: `const RELEASE = ${JSON.stringify(release)};\n${code}`,
      })
    },
  },
})

async function workerCode() {
  const [output] = (await build({
    configFile: false,
    logLevel: "warn",
    build: {
      write: false,
      lib: {
        entry: resolve(app, "src/service-worker/service-worker.ts"),
        formats: ["iife"],
        name: "serviceWorker",
      },
    },
  })) as Rolldown.RolldownOutput[]
  return output!.output[0].code
}
