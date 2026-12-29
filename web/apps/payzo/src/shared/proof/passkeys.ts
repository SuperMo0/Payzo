import {
  type PublicKeyCredentialCreationOptionsJSON,
  type PublicKeyCredentialRequestOptionsJSON,
  startAuthentication,
  startRegistration,
  WebAuthnAbortService,
} from "@simplewebauthn/browser"

/*
 * Asks the phone for Face ID, a fingerprint or its own code. The options come from the server, and what
 * the phone signs goes back to it. The server checks everything.
 *
 * Newer browsers can read these options by themselves (`parseRequestOptionsFromJSON`), but an iPhone only
 * since iOS 18.4 and Chrome since version 129. This library does it for the older ones, too. It loads only
 * for somebody who uses Face ID.
 */

/** The person closed the phone's question, or didn't answer it. Browsers don't say which. */
const isCancelled = (error: unknown) =>
  error instanceof Error &&
  (error.name === "NotAllowedError" || error.name === "AbortError")

/** Uses the passkey of this phone. Gives nothing if the person changed their mind. */
export async function signWithPasskey(options: unknown) {
  try {
    return await startAuthentication({
      optionsJSON: options as PublicKeyCredentialRequestOptionsJSON,
    })
  } catch (error) {
    if (isCancelled(error)) return undefined
    throw error
  }
}

/** Takes the phone's question away, if there is one. It is then as if the person had closed it. */
export const closeQuestion = () => {
  WebAuthnAbortService.cancelCeremony()
}

/**
 * Makes a passkey on this phone. Gives nothing if the person changed their mind, and "exists" if the
 * phone has one for Payzo already.
 */
export async function makePasskey(options: unknown) {
  try {
    return await startRegistration({
      optionsJSON: options as PublicKeyCredentialCreationOptionsJSON,
    })
  } catch (error) {
    if (isCancelled(error)) return undefined
    if (error instanceof Error && error.name === "InvalidStateError")
      return "exists"
    throw error
  }
}
