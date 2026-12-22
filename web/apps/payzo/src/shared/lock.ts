import { create } from "zustand"
import { request } from "./api/request"
import {
  isSignedInHere,
  lock,
  noteUse,
  timeUntilLock,
  useLock,
} from "./api/session"

/*
 * Locks the app when nobody has used it for five minutes. The server does the same, and decides:
 * without this file, it would refuse everything all the same, but what is on the screen would stay
 * there.
 *
 * The server can't see a finger on the screen, so the app tells it. That is the only request that
 * counts as use. What the app asks by itself, such as after a lost connection, keeps nothing open.
 */

const ACTIVITY = "/api/v1/session/activity"

/**
 * How often the server hears that somebody uses the app. So the app can lock this much too early, and
 * never too late.
 */
const TELL_EVERY_MS = 30_000

/** How long before it locks the app says so, for whoever reads or listens without touching anything. */
const WARN_BEFORE_MS = 30_000

/** Whether the app locks in a moment. */
export const useLocksSoon = create<{ soon: boolean }>()(() => ({ soon: false }))

let toldAt = 0
let timer: ReturnType<typeof setTimeout> | undefined

/** Call it once, when the app starts. */
export function watchUse() {
  const quietly = { capture: true, passive: true }
  // A finger that scrolls has touched the screen first. A mouse wheel hasn't, and a screen reader may
  // only click.
  for (const event of ["pointerdown", "keydown", "wheel", "click"])
    window.addEventListener(event, onUse, quietly)
  // While a phone sleeps, its timers stand still.
  document.addEventListener("visibilitychange", lockInTime)
  useLock.subscribe(lockInTime) // somebody signed in, or unlocked
  lockInTime()
}

function lockInTime() {
  clearTimeout(timer)
  const isOpen = isSignedInHere() && !useLock.getState().locked
  const left = isOpen ? timeUntilLock() : 0
  const untilWarning = left - WARN_BEFORE_MS
  useLocksSoon.setState({ soon: left > 0 && untilWarning <= 0 })
  if (left > 0)
    timer = setTimeout(lockInTime, untilWarning > 0 ? untilWarning : left)
  else if (isOpen) lock()
}

function onUse({ isTrusted }: Event) {
  lockInTime() // first, because a tap after an hour comes too late
  if (!isTrusted || !isSignedInHere() || useLock.getState().locked) return
  const now = Date.now()
  if (Math.abs(now - toldAt) < TELL_EVERY_MS) return
  toldAt = now
  request(ACTIVITY, { method: "POST" })
    .then(() => {
      noteUse(now)
      lockInTime()
    })
    // Without a connection, the time goes on, for the server too. If the server has locked the phone or
    // signed it out, `request` has seen to that.
    .catch(() => undefined)
}
