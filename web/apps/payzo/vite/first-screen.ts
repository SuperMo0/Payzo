import { readFileSync, writeFileSync } from "node:fs"
import { SourceMap, type SourceMapPayload } from "node:module"
import { resolve } from "node:path"
import { build, type Rolldown } from "vite"
import { compress } from "./brotli.ts"

/*
 * What a phone downloads before it shows Home for the first time. `pnpm size` in web/ fails when that
 * passes the limit in first-screen.json, and names what grew since the sizes in there were recorded.
 * After raising the limit, or making the app smaller, run `pnpm size --record`.
 */

type Sizes = Record<string, number>
type FirstScreen = {
  /** In bytes, the way they travel: compressed. The fonts already are. */
  limits: { code: number; fonts: number }
  /** What the page, styles and code are made of. Compressed one by one, so they add up to more. */
  code: Sizes
  fonts: Sizes
}
type File = Rolldown.OutputChunk | Rolldown.OutputAsset

const app = resolve(import.meta.dirname, "..")
const recordFile = resolve(app, "first-screen.json")

const contentOf = (file: File) =>
  file.type === "chunk" ? file.code : file.source
const isFont = ({ fileName }: File) => fileName.endsWith(".woff2")
/** Its name without the part that changes with its content. */
const nameOf = ({ fileName }: File) =>
  fileName.replace(/^assets\/(.*)-.{8}(\.\w+)$/, "$1$2")
const sum = (sizes: number[]) => sizes.reduce((total, size) => total + size, 0)
const kB = (bytes: number) => `${(bytes / 1000).toFixed(1)} kB`

/** What the page asks for by itself, what that imports, and the code of Home. */
async function firstScreenFiles() {
  const { output } = (await build({
    root: app,
    logLevel: "error",
    build: { write: false, sourcemap: "hidden" },
  })) as Rolldown.RolldownOutput
  const built = new Map(output.map((file) => [file.fileName, file]))
  const home = output.find(
    (file) =>
      file.type === "chunk" &&
      file.isDynamicEntry &&
      file.facadeModuleId?.includes("/src/routes/index.tsx"),
  )
  const page = built.get("index.html")!
  const asked = Array.from(
    contentOf(page)
      .toString()
      .matchAll(/<(?:script|link)\b[^>]*>/g),
    ([tag]) => tag,
  )
    .filter((tag) =>
      /<script|rel="(stylesheet|preload|modulepreload)"/.test(tag),
    )
    // A font for the other language.
    .filter((tag) => !tag.includes('media="not all"'))
    .map((tag) => /(?:src|href)="\/([^"]+)"/.exec(tag)![1]!)

  const names = new Set(["index.html", home!.fileName, ...asked])
  for (const name of names) {
    const file = built.get(name)!
    if (file.type === "chunk")
      for (const needed of file.imports) names.add(needed)
  }
  return Array.from(names, (name) => built.get(name)!)
}

/** The package that a line of code comes from, or our own folder. */
const ownerOf = (source: string) =>
  /.*\/node_modules\/((?:@[^/]+\/)?[^/]+)/.exec(source)?.[1] ??
  /\b(packages\/[^/]+|src)\//.exec(source)?.[1] ??
  "the bundler"

/** How much each package, and each part of our own, adds to these files. */
function sizesByOwner(files: File[]): Sizes {
  const code = new Map<string, string>()
  const add = (owner: string, text: string) =>
    code.set(owner, (code.get(owner) ?? "") + text)

  for (const file of files) {
    if (file.type === "asset" || !file.map) {
      add(nameOf(file), contentOf(file).toString())
      continue
    }
    const map = new SourceMap(file.map as unknown as SourceMapPayload)
    for (const [number, line] of file.code.split("\n").entries()) {
      for (const [column, character] of Array.from(line).entries()) {
        const { originalSource = "" } = map.findEntry(number, column) as {
          originalSource?: string
        }
        add(ownerOf(originalSource), character)
      }
    }
  }
  return Object.fromEntries(
    Array.from(
      code,
      ([owner, text]) => [owner, compress(text).length] as const,
    ).sort(([, one], [, other]) => other - one),
  )
}

const files = await firstScreenFiles()
const fonts = files.filter(isFont)
const code = files.filter((file) => !isFont(file))
const sizes = {
  code: sizesByOwner(code),
  fonts: Object.fromEntries(
    fonts.map((font) => [nameOf(font), contentOf(font).length]),
  ),
}
const totals = {
  code: sum(code.map((file) => compress(contentOf(file)).length)),
  fonts: sum(Object.values(sizes.fonts)),
}

const record = JSON.parse(readFileSync(recordFile, "utf8")) as FirstScreen
if (process.argv.includes("--record")) {
  const now: FirstScreen = { limits: record.limits, ...sizes }
  writeFileSync(recordFile, `${JSON.stringify(now, null, 2)}\n`)
}

for (const kind of ["code", "fonts"] as const) {
  const [total, limit] = [totals[kind], record.limits[kind]]
  const what = kind === "code" ? "Page, styles and code" : "Fonts"
  console.log(`${what}: ${kB(total)} of at most ${kB(limit)}`)
  if (total <= limit) continue

  process.exitCode = 1
  console.error("Too much for a first visit. What grew:")
  const before = record[kind]
  const grown = Object.entries(sizes[kind])
    .map(([name, size]) => ({ name, by: size - (before[name] ?? 0) }))
    .filter(({ by }) => by >= 100) // the rest is noise
    .sort((one, other) => other.by - one.by)
  for (const { name, by } of grown)
    console.error(`  +${kB(by)}  ${name}${name in before ? "" : " (new)"}`)
}
