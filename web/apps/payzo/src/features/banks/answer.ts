import type { FinishLinkRequest } from "@/shared/api/generated/model"

/** The page to which a bank sends people back. Each connection to banks has its own. */
const PAGE = /^\/bank-link\/([^/]+)$/

/**
 * Takes a bank's answer out of the address, before anything else in the app looks there. It holds a code
 * that is worth something for a minute, and nobody should find it later in the history of the phone.
 */
function takeFromAddress(): FinishLinkRequest | undefined {
  const { pathname, search } = window.location
  const connection = PAGE.exec(pathname)?.[1]
  if (!connection || !search) return undefined
  window.history.replaceState(null, "", pathname)
  const given = new URLSearchParams(search)
  return {
    connection,
    code: given.get("code"),
    state: given.get("state"),
    iss: given.get("iss"),
    error: given.get("error"),
  }
}

let answer = takeFromAddress()

/** Gives the answer once, because it counts once. */
export function takeAnswer() {
  const taken = answer
  answer = undefined
  return taken
}

/** For another try, when it may never have reached Payzo. */
export function keepAnswer(unsent: FinishLinkRequest) {
  answer = unsent
}
