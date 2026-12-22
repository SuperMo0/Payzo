import { readFile } from "node:fs/promises"
import { resolve } from "node:path"
import type { Plugin } from "vite"

const ICONS = [
  { file: "icon-192.png", sizes: "192x192" },
  { file: "icon-512.png", sizes: "512x512" },
  { file: "icon-maskable-512.png", sizes: "512x512", purpose: "maskable" },
]

/** What a phone reads when somebody adds the app to the home screen. */
const MANIFEST = {
  id: "/",
  name: "بايزو",
  short_name: "بايزو",
  description: "ادفع واستلم بالليرة، من حسابك في البنك وإليه مباشرةً.",
  lang: "ar",
  dir: "rtl",
  start_url: "/",
  scope: "/",
  display: "standalone",
  // While the app opens. After that, its own theme decides.
  background_color: "#ffffff",
  theme_color: "#ffffff",
}

/**
 * Adds `manifest.webmanifest` to the built app. The names of its icons change with what is in them,
 * because a phone that has the app only fetches an icon again when its address is new.
 */
export function manifest(): Plugin {
  const fileName = "manifest.webmanifest"
  const icons: { id: string; sizes: string; purpose?: string }[] = []
  return {
    name: "payzo-manifest",
    apply: "build",
    async buildStart() {
      icons.length = 0
      for (const { file, ...icon } of ICONS) {
        const path = resolve(import.meta.dirname, "../src/icons", file)
        const source = await readFile(path)
        icons.push({
          id: this.emitFile({ type: "asset", name: file, source }),
          ...icon,
        })
      }
    },
    generateBundle() {
      const content = {
        ...MANIFEST,
        icons: icons.map(({ id, ...icon }) => ({
          src: `/${this.getFileName(id)}`,
          type: "image/png",
          ...icon,
        })),
      }
      const source = JSON.stringify(content)
      this.emitFile({ type: "asset", fileName, source })
    },
    transformIndexHtml: () => [
      {
        tag: "link",
        attrs: { rel: "manifest", href: `/${fileName}` },
        injectTo: "head",
      },
    ],
  }
}
