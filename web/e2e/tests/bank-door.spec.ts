import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import { expect, test } from "@playwright/test"
import { compose } from "../stack.ts"
import { accountsAtBank, sendBack, tellBank } from "../test-bank.ts"

// deploy/test-bank/Caddyfile stands in front of the test bank. People and servers come in through different
// doors, and the second one is only for partners with a certificate.

/** Asks for an address from inside the stack, where Payzo's own servers are, and gives what was printed. */
function ask(address: string, ...options: string[]) {
  try {
    return compose(
      ...["exec", "-T", "web", "wget", "-S", "-O-", "-T", "5"],
      ...options,
      address,
    )
  } catch (error) {
    return String((error as { stderr: unknown }).stderr)
  }
}

/** Brings something to Payzo's program in front, at one of its ports. The path goes out as it is written, and a browser would tidy it first. */
const knock = (port: number, path: string, method = "--post-data=a.b.c") =>
  ask(
    `http://127.0.0.1:${port}${path}`,
    "--header=Content-Type: application/jwt",
    method,
  )

test("only what people need is behind the door for people, also for whoever writes a certificate into a header", () => {
  const certificate = readFileSync(
    resolve(
      import.meta.dirname,
      "../../../deploy/test-bank/local-only/payzo.crt",
    ),
    "utf8",
  )
    .split("\n")
    .filter((line) => !line.startsWith("-----"))
    .join("")
  const header = `--header=X-Client-Certificate: ${certificate}`

  // It answers, because there is no request to link an account.
  expect(ask("http://test-bank:8090/authorize", header)).toContain(
    "400 Bad Request",
  )
  for (const path of [
    ".well-known/openid-configuration",
    "par",
    "token",
    "userinfo",
    "phone-match",
    "payments",
    "payment-status",
    "account-name",
    "revoke",
    "health",
    // The program in front and the one behind it don't read a slash in disguise in the same way.
    "_content/x%2Fy/../../userinfo",
    "_content/x%2fy/%2e%2e/%2E%2E/.well-known/openid-configuration",
  ])
    expect(ask(`http://test-bank:8090/${path}`, header), path).toContain(
      "404 Not Found",
    )
})

test("a certificate that somebody writes into a header doesn't arrive behind the door for people", () => {
  // The same door, with a program behind it that repeats what it was given.
  const behind = `:9999
respond "came: {header.X-Client-Certificate}, language: {header.Accept-Language}"`
  const said = compose(
    ...["run", "--rm", "--no-deps", "-T", "-e", "GATEWAY=127.0.0.1:9999"],
    ...["--entrypoint", "sh", "test-bank", "-c"],
    `
      printf '%s' '${behind}' > /tmp/behind
      caddy run --config /tmp/behind --adapter caddyfile 2>/dev/null &
      caddy run --config /etc/caddy/Caddyfile --adapter caddyfile 2>/dev/null &
      for i in 1 2 3 4 5 6 7 8 9 10; do
        wget -qO- --header 'X-Client-Certificate: forged' --header 'Accept-Language: ar' http://127.0.0.1:8090/authorize && exit
        sleep 1
      done
    `,
  )

  expect(said).toBe("came: , language: ar")
})

test("nobody gets in through the door for servers without a certificate", () => {
  const answer = ask(
    "https://test-bank:8443/.well-known/openid-configuration",
    "--no-check-certificate",
  )

  expect(answer).not.toContain("HTTP/")
  expect(answer).toMatch(/certificate required|error/i)
})

test("no door of the bank leads to the controls that make it difficult", () => {
  // Inside the bank they answer. So below it is the way that is missing, and not the controls.
  expect(accountsAtBank("+963944000000")).toEqual([])

  const controls = ["accounts/search", "accounts/jasmine/1"]
  for (const path of controls) {
    // Through the door for people, at the bank's own port, and at that of the controls.
    expect(ask(`http://test-bank:8090/${path}`), path).toContain("404")
    expect(ask(`http://test-bank:8081/${path}`), path).toMatch(/refused/)
    expect(ask(`http://test-bank-gateway:8081/${path}`), path).toMatch(
      /bad address|not known/,
    )
    // Whoever tells the bank's usual port that they mean the other one gets nothing either.
    const inside = compose(
      ...["exec", "-T", "test-bank", "sh", "-c"],
      `wget -S -O- --header 'Host: test-bank-gateway:8081' 'http://test-bank-gateway:8080/${path}' 2>&1 || true`,
    )
    expect(inside, path).toContain("404 Not Found")
  }

  // Other computers don't reach them: only what is named here is published. On Linux, a program on the computer that runs the stack still
  // does, by the container's own address (TEST-1 in the threat model).
  const { services } = JSON.parse(compose("config", "--format", "json")) as {
    services: Record<string, { ports?: { target: number }[] }>
  }
  expect(services["test-bank-gateway"]?.ports ?? []).toEqual([])
  expect(services["test-bank"]?.ports?.map((port) => port.target)).toEqual([
    8090,
  ])
})

test("the address of the app doesn't lead to the door at which banks bring messages", () => {
  // The server behind it has that door: it would say that this isn't a message (400).
  for (const path of [
    "/api/v1/bank-messages/test-banks",
    "/api/v1/bank-messages/test-banks/",
    "/API/V1/Bank-Messages/test-banks",
    "/api/v1/%62ank-messages/test-banks",
    "/api/v1/bank-messages%2Ftest-banks",
    "/api/v1//bank-messages/test-banks",
    "/api/v1/x/../bank-messages/test-banks",
    "/api/v1/bank-links/%2e%2e/bank-messages/test-banks",
    "/api/v1/x%2Fy/../bank-messages/test-banks",
    "/api/x%2fy/%2e%2E/v1/bank-messages/test-banks",
  ])
    expect(knock(8080, path), path).toContain("404 Not Found")
  // A slash in disguise is fine where it belongs.
  expect(
    knock(8080, "/api/v1/session?from=%2Fpay", "--header=Accept: */*"),
  ).toContain('"isSignedIn":false')
})

test("the door for banks has a port of its own, which leads nowhere else and isn't published", () => {
  // From inside of the container, because nobody else reaches it.
  const door = "/api/v1/bank-messages/test-banks"
  expect(knock(8081, door)).toContain("400 Bad Request")
  expect(knock(8081, "/api/v1/bank-messages/no-bank")).toContain(
    "404 Not Found",
  )
  expect(knock(8081, door, "--header=Accept: */*"), "GET").toContain(
    "404 Not Found",
  )
  for (const path of [
    "/",
    "/api/v1/session/unlock",
    "/api/v1/bank-keys",
    "/api/v1/bank-messages/../session/unlock",
    "/api/v1/bank-messages/%2e%2e/session/unlock",
    "/api/v1/bank-messages/x%2Fy%2Fz/../../session/unlock",
    "/health/ready",
  ])
    expect(knock(8081, path), path).toContain("404 Not Found")

  const { services } = JSON.parse(compose("config", "--format", "json")) as {
    services: Record<string, { ports?: { target: number }[] }>
  }
  expect(services.web?.ports?.map((port) => port.target)).toEqual([8080])
})

test("false messages for the door for banks count for the address they come from", () => {
  // As a program in front of the door would say it. More than twice as many as one address may send in a minute, because a new minute can begin.
  const from = (address: string, times: number) =>
    compose(
      ...["exec", "-T", "web", "sh", "-c"],
      `for i in $(seq ${times}); do
        wget -S -O- --header 'Content-Type: application/jwt' --header 'X-Forwarded-For: ${address}' --post-data=a.b.c http://127.0.0.1:8081/api/v1/bank-messages/test-banks 2>&1 | grep -o 'HTTP/1.1 [0-9]*' | head -1
      done`,
    ).split("\n")
  // Another one in each run, because the last run may have been in the same minute.
  const last = Math.floor(Math.random() * 254) + 1
  const answers = from(`203.0.113.${last}`, 65)

  expect(answers[0]).toBe("HTTP/1.1 400")
  expect(answers).toContain("HTTP/1.1 429")
  expect(from(`198.51.100.${last}`, 1)).toEqual(["HTTP/1.1 400"])
})

test("a control for an account that nobody has says so", () => {
  expect(() => {
    tellBank({ bank: "jasmine", number: "1" }, {})
  }).toThrow(/404/)
  expect(() => {
    sendBack(crypto.randomUUID(), 1)
  }).toThrow(/404/)
})

test("nobody of Payzo reaches the gateway behind the doors", () => {
  expect(ask("http://test-bank-gateway:8080/health")).toMatch(
    /bad address|not known/,
  )
})
