import { afterEach, beforeEach, describe, expect, test, vi } from "vitest"
import { dayOf } from "../src/lib/dates.ts"
import { minutesAgo } from "../src/lib/minutes-ago.ts"

describe("the day of a payment", () => {
  test.each([
    ["2026-12-20T20:59:59Z", "2026-12-20"],
    ["2026-12-20T21:00:00Z", "2026-12-21"],
    ["2026-06-30T21:30:00Z", "2026-07-01"], // no summer time any more
  ])("%s is on %s in Damascus, wherever the phone is", (at, day) => {
    expect(dayOf(at)).toBe(day)
    expect(dayOf(new Date(at))).toBe(day)
  })

  test("is nothing for something that is no time", () => {
    expect(dayOf("soon")).toBe("")
  })
})

describe("how long ago it was", () => {
  beforeEach(() => {
    vi.useFakeTimers({ now: Date.parse("2026-12-20T08:00:00Z") })
  })
  afterEach(() => {
    vi.useRealTimers()
  })

  test.each([
    ["2026-12-20T07:57:10Z", "en", "western", "2 minutes ago"],
    ["2026-12-20T07:59:30Z", "en", "western", "this minute"],
    // The clock of the phone can be behind the server's.
    ["2026-12-20T08:00:30Z", "en", "western", "this minute"],
    ["2026-12-20T07:55:00Z", "ar", "western", "قبل 5 دقائق"],
    ["2026-12-20T07:55:00Z", "ar", "arabic", "قبل ٥ دقائق"],
  ] as const)("%s in %s with %s digits", (at, language, digits, text) => {
    expect(minutesAgo(at, { language, digits })).toBe(text)
  })
})
