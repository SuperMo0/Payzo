import { resolve } from "node:path"
import { cn } from "cn/vite"
import { build, type Plugin, type Rolldown } from "vite"

/** Puts `src/first-paint.ts` in the app's <head> as a small file that runs before the first paint. */
export function firstPaint(): Plugin {
  const name = "first-paint.js"
  const code = async () => {
    const [script] = (await build({
      configFile: false,
      logLevel: "warn",
      build: {
        write: false,
        lib: {
          entry: resolve(import.meta.dirname, "src/first-paint.ts"),
          formats: ["iife"],
          name: "firstPaint",
        },
      },
    })) as Rolldown.RolldownOutput[]
    return script!.output[0].code
  }

  return {
    name: "payzo-first-paint",
    async renderStart() {
      this.emitFile({ type: "asset", name, source: await code() })
    },
    configureServer({ middlewares }) {
      middlewares.use(`/${name}`, (_, response, next) => {
        code().then((source) => {
          response.setHeader("content-type", "text/javascript").end(source)
        }, next)
      })
    },
    transformIndexHtml: {
      order: "post",
      handler: (_, { bundle }) => {
        const built = Object.values(bundle ?? {}).find(
          (file) => file.type === "asset" && file.names.includes(name),
        )
        const src = `/${built?.fileName ?? name}`
        return [{ tag: "script", attrs: { src }, injectTo: "head" }]
      },
    },
  }
}

/**
 * What `cn` needs to know to merge class names, for `src/lib/cn.ts`. Its own tables are for every class
 * of Tailwind, which is 2 kB more on the first screen, and don't know our names from tokens.css. The file
 * isn't in git, so `virtual.d.ts` says what it holds. It is in `src`, because Vite watches no file in
 * `node_modules`: while developing, the browser would keep the old tables.
 */
export function classTables(): Plugin[] {
  const out = resolve(import.meta.dirname, "src/lib/cn-tables.ts")
  return [
    cn({
      cwd: import.meta.dirname,
      content: [
        "src/**/*.tsx",
        "../../apps/*/src/**/*.tsx",
        "../../gallery/stories/*.tsx",
      ],
      css: "src/styles.css",
      out,
    }),
    {
      name: "payzo-class-tables",
      resolveId: (id) => (id === "virtual:cn-tables" ? out : undefined),
    },
  ]
}
