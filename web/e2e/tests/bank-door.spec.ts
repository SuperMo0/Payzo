import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import { expect, test } from "@playwright/test"
import { compose } from "../stack.ts"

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
    "revoke",
    "health",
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

test("nobody of Payzo reaches the gateway behind the doors", () => {
  expect(ask("http://test-bank-gateway:8080/health")).toMatch(
    /bad address|not known/,
  )
})
