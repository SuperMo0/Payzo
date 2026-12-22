import { execFileSync } from "node:child_process"
import { resolve } from "node:path"

export const root = resolve(import.meta.dirname, "../..")

/** Runs `docker compose` on the stack under test and returns what it printed. */
export function compose(...args: string[]) {
  return execFileSync("docker", ["compose", ...args], {
    cwd: root,
    encoding: "utf8",
    stdio: ["ignore", "pipe", "pipe"], // on failure, the error shows what was printed
  }).trim()
}

/**
 * Starts the whole stack the way a developer does, but under its own name and on free ports, so
 * several checkouts can run their tests at once. Set PAYZO_URL, PAYZO_HTTPS_URL and PAYZO_TRACES_URL to
 * test a stack that is already running.
 */
export default function startStack() {
  if (process.env.PAYZO_URL) return

  process.env.COMPOSE_PROJECT_NAME = `payzo-test-${process.pid}`
  process.env.COMPOSE_PROFILES = "https" // for the tests in Safari's engine
  process.env.PAYZO_PORT = "0"
  process.env.PAYZO_HTTPS_PORT = "0"
  process.env.PAYZO_TRACES_PORT = "0"
  const stop = () => compose("down", "--volumes", "--rmi", "local")
  try {
    compose("up", "--build", "--wait")
  } catch (error) {
    console.error(compose("logs", "--no-color", "--tail", "50"))
    stop()
    throw error
  }

  // By this name, because a browser keeps the cookies of a sign-in only over HTTPS or on localhost.
  const address = (...service: [name: string, port: string]) =>
    compose("port", ...service).replace("127.0.0.1", "localhost")
  process.env.PAYZO_URL = `http://${address("web", "8080")}`
  process.env.PAYZO_HTTPS_URL = `https://${address("https", "8443")}`
  process.env.PAYZO_TRACES_URL = `http://${address("traces", "3000")}`
  return stop
}
