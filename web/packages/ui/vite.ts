import { resolve } from "node:path"
import { build, type Plugin, type Rolldown } from "vite"

/** Builds a script that needs no other file, for a place where the app's own code can't be. */
export async function scriptOnItsOwn(entry: string) {
  const [script] = (await build({
    configFile: false,
    logLevel: "warn",
    build: {
      write: false,
      lib: { entry, formats: ["iife"], name: "script" },
    },
  })) as Rolldown.RolldownOutput[]
  return script!.output[0].code
}

/** Puts `src/first-paint.ts` in the app's <head> as a small file that runs before the first paint. */
export function firstPaint(): Plugin {
  const name = "first-paint.js"
  const code = () =>
    scriptOnItsOwn(resolve(import.meta.dirname, "src/first-paint.ts"))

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
