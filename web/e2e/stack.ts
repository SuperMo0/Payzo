import { execFileSync } from "node:child_process"
import { once } from "node:events"
import { createServer } from "node:net"
import { resolve } from "node:path"

export const root = resolve(import.meta.dirname, "../..")

/** Runs `docker compose` on the stack under test and returns what it printed. */
export function compose(...args: string[]) {
  return execFileSync("docker", ["compose", ...args], {
    cwd: root,
    encoding: "utf8",
    maxBuffer: 256 * 1024 * 1024, // the logs of a whole run
    stdio: ["ignore", "pipe", "pipe"], // on failure, the error shows what was printed
  }).trim()
}

/**
 * Starts the whole stack the way a developer does, but under its own name and on free ports, so
 * several checkouts can run their tests at once. Set PAYZO_URL, PAYZO_HTTPS_URL, PAYZO_TRACES_URL
 * and PAYZO_INBOX_URL to test a stack that is already running.
 */
export default async function startStack() {
  if (process.env.PAYZO_URL) return

  process.env.COMPOSE_PROJECT_NAME = `payzo-test-${process.pid}`
  process.env.COMPOSE_PROFILES = "https" // for the tests in Safari's engine
  // Payzo and the test bank send people to each other, so each has to know the other's address before it starts.
  process.env.PAYZO_PORT = await freePort()
  process.env.PAYZO_HTTPS_PORT = await freePort()
  process.env.PAYZO_BANK_PORT = await freePort()
  process.env.PAYZO_TRACES_PORT = "0"
  process.env.PAYZO_INBOX_PORT = "0"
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
  process.env.PAYZO_INBOX_URL = `http://${address("inbox", "8025")}`
  return stop
}

async function freePort() {
  const server = createServer().listen(0, "127.0.0.1")
  await once(server, "listening")
  const { port } = server.address() as { port: number }
  server.close()
  await once(server, "close")
  return String(port)
}
