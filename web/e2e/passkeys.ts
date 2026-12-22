import type { Page } from "@playwright/test"

/**
 * Gives this page's browser Face ID, as Chrome plays it for tests: it makes real keys and signs with them,
 * and the "face" is always the right one. Everything else is what Chrome does on a phone.
 */
export async function addFaceId(page: Page) {
  const chrome = await page.context().newCDPSession(page)
  await chrome.send("WebAuthn.enable")
  const { authenticatorId } = await chrome.send(
    "WebAuthn.addVirtualAuthenticator",
    {
      options: {
        protocol: "ctap2",
        transport: "internal", // in the phone itself
        hasResidentKey: true,
        hasUserVerification: true,
        isUserVerified: true,
      },
    },
  )
  return {
    /** The keys that this phone has. */
    keys: async () =>
      (await chrome.send("WebAuthn.getCredentials", { authenticatorId }))
        .credentials,
    /** Somebody else looks at the phone from now on, or its owner again. */
    seesOwner: (isUserVerified: boolean) =>
      chrome.send("WebAuthn.setUserVerified", {
        authenticatorId,
        isUserVerified,
      }),
  }
}

/** The person closes the phone's question the next time it comes up. */
export const closeNextQuestion = (page: Page, which: "get" | "create") =>
  page.evaluate((which) => {
    const usual = navigator.credentials[which].bind(navigator.credentials)
    navigator.credentials[which] = () => {
      navigator.credentials[which] = usual
      return Promise.reject(new DOMException("closed", "NotAllowedError"))
    }
  }, which)
