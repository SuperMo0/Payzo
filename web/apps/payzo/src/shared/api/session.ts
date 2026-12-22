import { isInstalled } from "@/shared/is-installed"
import { RenewSessionResponse, type SessionResponse } from "./generated/model"
import { send, ServerError } from "./send"

/*
 * Who is signed in on this phone. The access token is kept in this file's memory and nowhere else, so
 * nothing that can read the phone's storage finds it. It lasts five minutes. The cookie that asks for
 * the next one is out of reach for every script, this one too. docs/adr/0003-signing-in.md has the
 * reasons.
 */

const SESSION = "/api/v1/session"

type Access = { token: string; until: number }

/**
 * `undefined` until the server is asked. "ended" means that somebody was signed in, until the server
 * signed this phone out.
 */
let access: Access | "nobody" | "ended" | undefined
let renewing: Promise<void> | undefined
let onChange = () => {}

/** Tells the app's other tabs that somebody signed in or out, because they share one cookie. */
const otherTabs = new BroadcastChannel("payzo.session")
otherTabs.onmessage = () => {
  access = undefined
  onChange()
}

/** Runs `listener` when somebody else is signed in than a moment ago, or nobody. */
export function onSessionChange(listener: () => void) {
  onChange = listener
}

/** Who is signed in: asks the server the first time, and answers from memory after that. */
export async function whoIsSignedIn() {
  if (access === undefined) await renewSession()
  return typeof access === "object" ? "customer" : access
}

/**
 * The token to send with a request, or nothing when nobody is signed in. An old one is renewed first,
 * and so is one that the server `refused`.
 */
export async function accessToken(refused?: string) {
  if (access === "nobody" || access === "ended") return undefined
  if (!access || access.token === refused || Date.now() >= access.until)
    await renewSession()
  return heldToken()
}

const heldToken = () => (typeof access === "object" ? access.token : undefined)

/** Somebody has just signed in on this phone. */
export function startSession(session: SessionResponse) {
  keep(session)
  rememberSignIn()
  otherTabs.postMessage("changed")
}

/** Signs this phone out on the server first, so a stolen token is worth nothing either. */
export async function signOut() {
  // An answer that is still on its way would bring the cookie back.
  await renewing?.catch(() => undefined)
  await send(SESSION, { method: "DELETE" })
  access = "nobody"
  onChange()
  otherTabs.postMessage("changed")
}

/** Forgets what is known, so the server is asked again. */
export function forgetSession() {
  access = undefined
}

/** However many requests need a new token at once, only one asks for it. */
function renewSession() {
  renewing ??= renew().finally(() => {
    renewing = undefined
  })
  return renewing
}

async function renew() {
  if (isCopiedFromSafari()) {
    access = "nobody"
    return
  }
  const before = heldToken()
  try {
    const { session } = await send<RenewSessionResponse>(SESSION, {
      method: "POST",
      schema: RenewSessionResponse,
    })
    if (session) keep(session)
    else access = "nobody"
  } catch (error) {
    // Without an answer, nobody is signed out: the next request tries again.
    if (!(error instanceof ServerError && error.status === 401)) throw error
    access = "ended"
  }
  if (before && !heldToken()) onChange()
}

/** Says that somebody signed in here, and not who. */
const SIGNED_IN_HERE = "payzo.signed-in-here"

function rememberSignIn() {
  try {
    localStorage.setItem(SIGNED_IN_HERE, "yes")
  } catch {
    // The browser doesn't let sites store anything, and then it keeps no cookies either.
  }
}

/**
 * On an iPhone or a Mac, an app that is added to the home screen or the Dock starts with a copy of
 * Safari's cookies, and with nothing else that Safari keeps. If both used the same token, the server
 * would take one of them for a thief and sign out both. So the app leaves the copy alone, and people
 * sign in there once.
 */
function isCopiedFromSafari() {
  if (!isInstalled()) return false
  try {
    return localStorage.getItem(SIGNED_IN_HERE) === null
  } catch {
    return false
  }
}

/** A little less than its real time, for the way to the server. */
const MARGIN_SECONDS = 10

function keep({ accessToken, expiresInSeconds }: SessionResponse) {
  const until = Date.now() + (expiresInSeconds - MARGIN_SECONDS) * 1000
  access = { token: accessToken, until }
}
