import { createHash } from "node:crypto"
import { readFile } from "node:fs/promises"
import { resolve } from "node:path"
import { scriptOnItsOwn } from "@payzo/ui/vite"
import type { Plugin } from "vite"

const app = resolve(import.meta.dirname, "..")

/**
 * Everything a screen can need. The phone fetches the icons by itself, and adding the app to it needs
 * a connection anyway, so the guide for that stays out. `pnpm size` has a limit for the whole.
 */
const isKept = (name: string) =>
  /\.(js|css|woff2)$/.test(name) && !name.includes("/install-guide-")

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
      const code = await scriptOnItsOwn(
        resolve(app, "src/service-worker/service-worker.ts"),
      )
      const page = bundle["index.html"]
      if (page?.type !== "asset") throw new Error("The app has no page")
      const files = Object.keys(bundle)
        .filter(isKept)
        .map((name) => `/${name}`)
        .sort()
      // The browser keeps the page together with its rules, so new rules are a new release too.
      const rules = await readFile(resolve(app, "../../Caddyfile"))
      const parts = [code, page.source, files, rules]
      const id = hash(parts.map(String).join("\n"), "hex").slice(0, 12)

      // The page has to know its release too: see src/shared/releases.
      page.source = String(page.source).replace(
        "</head>",
        `  <meta name="release" content="${id}" />\n  </head>`,
      )
      const release = {
        id,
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
