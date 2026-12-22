import { isInstalled } from "@/shared/is-installed"
import { SessionResponse } from "./generated/model"
import { send, ServerError } from "./send"

/*
 * Who is signed in on this phone. The session is a cookie that no script can read, this one neither,
 * so the app asks the server. docs/adr/0003-signing-in.md has the reasons.
 */

const SESSION = "/api/v1/session"

/** "ended" means that somebody was signed in here, until the server signed this phone out. */
type Who = "customer" | "nobody" | "ended"

/** `undefined` until the server is asked. */
let who: Who | undefined
let asking: Promise<Who> | undefined
let onChange = () => {}

/** Tells the app's other tabs that somebody signed in or out, because they share one cookie. */
const otherTabs = new BroadcastChannel("payzo.session")
otherTabs.onmessage = () => {
  who = undefined
  onChange()
}

/** Runs `listener` when somebody else may be signed in than a moment ago, or nobody. */
export function onSessionChange(listener: () => void) {
  onChange = listener
}

/** Who is signed in: asks the server the first time, and answers from memory after that. */
export async function whoIsSignedIn() {
  if (who) return who
  asking ??= ask().finally(() => {
    asking = undefined
  })
  const answer = await asking
  who ??= answer // signing in or out meanwhile counts more
  return who
}

/** Somebody has just signed in on this phone. */
export function startSession() {
  who = "customer"
  wasHere.remember()
  otherTabs.postMessage("changed")
}

/** The server no longer knows whoever sent a request, so the app finds out who is signed in now. */
export function sessionWasRefused() {
  if (who !== "customer") return
  who = undefined
  onChange()
}

export async function signOut() {
  try {
    await send(SESSION, { method: "DELETE" })
  } catch (error) {
    const wasOver = error instanceof ServerError && error.status === 401
    if (!wasOver) throw error
  }
  who = "nobody"
  wasHere.forget()
  onChange()
  otherTabs.postMessage("changed")
}

/** Forgets what is known, so the server is asked again. */
export function forgetSession() {
  who = undefined
}

async function ask(): Promise<Who> {
  const signedInBefore = wasHere.isKnown()
  // On an iPhone or a Mac, an app on the home screen or in the Dock starts with a copy of Safari's
  // cookies, and with nothing else that Safari keeps. The app leaves that session to Safari: people
  // sign in there once, and can sign out of one without the other.
  if (isInstalled() && !signedInBefore) return "nobody"
  const { isSignedIn } = await send<SessionResponse>(SESSION, {
    schema: SessionResponse,
  })
  if (isSignedIn) {
    wasHere.remember()
    return "customer"
  }
  wasHere.forget()
  return signedInBefore ? "ended" : "nobody"
}

const NAME = "payzo.signed-in-here"

/** Whether somebody is signed in here, as far as the phone knows, and not who. */
const wasHere = {
  isKnown: () => storage()?.getItem(NAME) != null,
  remember: () => storage()?.setItem(NAME, "yes"),
  forget: () => storage()?.removeItem(NAME),
}

/** A browser that lets no site store anything keeps no cookies either, so nobody can sign in there. */
function storage() {
  try {
    return window.localStorage
  } catch {
    return undefined
  }
}
