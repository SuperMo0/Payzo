type Telemetry = typeof import("./telemetry")

let arrive: (telemetry: Telemetry) => void
const telemetry = new Promise<Telemetry>((resolve) => {
  arrive = resolve
})

/**
 * Starts telemetry. It is an eighth of the app's first download and no use to whoever waits for a
 * screen, so it comes once the first screen is done, or with the first error. Calling this again does
 * no harm.
 */
export async function startTelemetry() {
  try {
    arrive(await import("./telemetry"))
  } catch {
    // No connection. Nobody notices, and the next call tries again.
  }
}

/**
 * Sends an error to telemetry: what kind it is and where in the code it happened. Its message stays
 * on the phone, because it can hold personal data. `apiPath` is the API call that caused it.
 */
export function recordError(error: unknown, apiPath?: string) {
  console.error(error)
  const happenedAt = Date.now()
  void startTelemetry()
  void telemetry.then(({ sendError }) => {
    sendError({ error, happenedAt, apiPath })
  })
}
