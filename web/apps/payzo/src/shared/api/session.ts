import * as z from "zod/mini"
import { create } from "zustand"
import { isInstalled } from "@/shared/installed"
import { useMoney } from "@/shared/money"
import { SessionResponse } from "./generated/model"
import { queryClient } from "./query-client"
import { send, ServerError } from "./send"

/*
 * Who is signed in on this phone, and whether the app is locked. The session is a cookie that no script
 * can read, this one neither, so only the server knows. docs/adr/0003-signing-in.md has the reasons.
 *
 * A phone where somebody has signed in remembers that much, when they last used the app, and whether
 * Face ID is turned on. So it opens the app's screens at once, or its lock screen, also without a
 * connection, and before the server has said a word. Nothing about the person can show by mistake,
 * because it all comes from the server, which looks at the cookie every time.
 */

const SESSION = "/api/v1/session"
const NAME = "payzo.signed-in-here"

/**
 * The server locks a phone after the same time (`SessionLock.cs`), and its answer counts. This one only
 * takes what is on the screen away, as nobody else could.
 */
export const LOCK_AFTER_MS = 5 * 60_000

/** What the phone knows about somebody who is signed in here, and never who they are. */
const Here = z.object({ usedAt: z.number(), hasPasskey: z.boolean() })
type Here = z.infer<typeof Here>

const wasHere = {
  read: (): Here | undefined => {
    const stored = storage()?.getItem(NAME)
    if (stored == null) return undefined
    try {
      return Here.parse(JSON.parse(stored))
    } catch {
      return { usedAt: 0, hasPasskey: false } // from an older version, or changed by somebody
    }
  },
  write: (here: Here) => {
    try {
      storage()?.setItem(NAME, JSON.stringify(here))
    } catch {
      // The phone is full. Then the app asks the server first, every time it opens.
    }
  },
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

/** Also true for a time that is still to come, because then somebody has changed the phone's clock. */
const isLongAgo = (time: number) => Math.abs(Date.now() - time) >= LOCK_AFTER_MS

/** "ended" means that somebody was signed in here, until the server signed this phone out. */
type Who = "customer" | "nobody" | "ended"

const atStart = wasHere.read()
/** `undefined` until somebody has to ask the server. */
let who: Who | undefined = atStart && "customer"
/** When somebody last used the app in this tab. The other tabs write theirs on the phone. */
let usedAt = atStart?.usedAt ?? 0
let asking: Promise<Who> | undefined
let onChange = () => {}

type Lock = {
  /** The lock screen takes the place of every screen for customers. */
  locked: boolean
  /** Whether Face ID or a fingerprint is turned on for this phone. */
  hasPasskey: boolean
  /** Rises when somebody else may have signed in. Then nothing of what is on the screen, or was typed there, may stay. */
  person: number
}
export const useLock = create<Lock>()(() => ({
  locked: atStart !== undefined && isLongAgo(atStart.usedAt),
  hasPasskey: atStart?.hasPasskey ?? false,
  person: 0,
}))

/** What the other tabs hear when it is still the same person, who unlocked the app or turned Face ID on. */
const SAME = "same person"

/**
 * Tells the app's other tabs that somebody signed in or out or unlocked, because they share one cookie. A tab in the background
 * can sleep through all of that, and then asks who is signed in when it already is somebody else. So only this message says
 * whether to keep what was typed there. Every other one counts as somebody else, also those of an older release.
 */
const otherTabs = new BroadcastChannel("payzo.session")
otherTabs.onmessage = ({ data }) => {
  askAgain(data === SAME)
}
// A page that comes back from the browser's memory has heard nothing meanwhile.
window.addEventListener("pageshow", ({ persisted }) => {
  if (persisted) return
})

/** Finds out who is signed in now. */
function askAgain(isSamePerson = false) {
  who = undefined
  if (!isSamePerson) useLock.setState(({ person }) => ({ person: person + 1 }))
  onChange()
}

/** Runs `listener` when somebody else may be signed in than a moment ago, or nobody. */
export function onSessionChange(listener: () => void) {
  onChange = listener
}

/** Who is signed in: asks the server unless it is known, and answers from memory after that. */
export async function whoIsSignedIn() {
  if (who) return who
  asking ??= ask().finally(() => {
    asking = undefined
  })
  const answer = await asking
  who ??= answer // signing in or out meanwhile counts more
  return who
}

/**
 * Finds out whether what the phone remembers is still true. Call it once, when the app starts: it is
 * open already, so nobody waits for this.
 */
export async function checkSession() {
  if (who !== "customer") return
  try {
    const answer = await queryClient.query({
      queryKey: ["session"],
      queryFn: ask,
      networkMode: "online", // without a connection, it asks as soon as there is one
    })
    if (answer === "customer") return
    who = answer
    onChange()
  } catch {
    // The server can't say. If the session is over, it refuses the next request for something personal.
    // Or somebody signed in or out meanwhile, and `onChange` has thrown this question away.
  }
}

/** Somebody has just signed in on this phone. */
export function startSession() {
  who = "customer"
  noteUse()
  setLock({ locked: false, hasPasskey: false })
  otherTabs.postMessage("changed")
}

/** The server no longer knows whoever sent a request, so the app finds out who is signed in now. */
export function sessionWasRefused() {
  if (who === "customer") askAgain()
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

/** Whether somebody is signed in here, as far as the phone knows. */
export const isSignedInHere = () => who === "customer"

/** Somebody used the app at this time, and the server knows it. */
export function noteUse(time = Date.now()) {
  usedAt = time
  const { hasPasskey } = useLock.getState()
  wasHere.write({ usedAt, hasPasskey })
}

/** How long the app stays open if nobody uses it any more, in any of its tabs. */
export function timeUntilLock() {
  const last = Math.max(usedAt, wasHere.read()?.usedAt ?? 0)
  return isLongAgo(last) ? 0 : last + LOCK_AFTER_MS - Date.now()
}

/** Puts the lock screen up, and forgets everything that the server said about the person. */
export function lock() {
  if (useLock.getState().locked) return
  useLock.setState({ locked: true })
  queryClient.clear()
}

/** The server has let the person back in. */
export function unlocked() {
  noteUse()
  setLock({ locked: false })
  onChange()
  otherTabs.postMessage("changed")
}

/** Face ID was turned on or off for this phone. */
export function setHasPasskey(hasPasskey: boolean) {
  setLock({ hasPasskey })
  otherTabs.postMessage(SAME)
}

function setLock(change: Partial<Lock>) {
  useLock.setState(change)
  wasHere.write({ usedAt, hasPasskey: useLock.getState().hasPasskey })
}

async function ask(): Promise<Who> {
  const signedInBefore = wasHere.read() !== undefined
  // On an iPhone or a Mac, an app on the home screen or in the Dock starts with a copy of Safari's
  // cookies, and with nothing else that Safari keeps. The app leaves that session to Safari: people
  // sign in there once, and can sign out of one without the other.
  if (isInstalled() && !signedInBefore) return "nobody"
  const { isSignedIn, isLocked, hasPasskey, isTestMoney } =
    await send<SessionResponse>(SESSION, { schema: SessionResponse })
  useMoney.setState({ isTest: isTestMoney })
  if (!isSignedIn) {
    wasHere.forget()
    return signedInBefore ? "ended" : "nobody"
  }
  who ??= "customer" // before the clock of the lock starts, which looks at it
  if (isLocked) lock()
  // The app starts here, or another tab has unlocked it.
  else if (timeUntilLock() === 0) noteUse()
  setLock({ locked: isLocked, hasPasskey })
  return "customer"
}
