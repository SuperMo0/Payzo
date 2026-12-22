import { writeFile } from "node:fs/promises"
import { resolve } from "node:path"
import { brotliCompressSync } from "node:zlib"
import type { Plugin } from "vite"

const TEXT = /\.(html|js|css|svg|webmanifest)$/

/** Brotli at its strongest. Too slow to do for every visitor, so it is done once. */
export const compress = (content: string | Uint8Array) =>
  brotliCompressSync(content)

/**
 * Puts a compressed copy, such as `index.js.br`, beside each file of text. Caddy sends it to browsers
 * that can read it, which are nearly all of them. It is a sixth smaller than what Caddy makes itself.
 */
export const brotliCopies = (): Plugin => ({
  name: "payzo-brotli-copies",
  apply: "build",
  writeBundle: {
    order: "post",
    async handler({ dir }, bundle) {
      await Promise.all(
        Object.values(bundle)
          .filter(({ fileName }) => TEXT.test(fileName))
          .map((file) =>
            writeFile(
              resolve(dir!, `${file.fileName}.br`),
              compress(file.type === "chunk" ? file.code : file.source),
            ),
          ),
      )
    },
  },
})
