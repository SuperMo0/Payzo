import { type CDPSession, expect, type Page } from "@playwright/test"
import { tapPin } from "./customer.ts"

/** The keys that a phone has, as Chrome plays it. */
const keysOf = async (chrome: CDPSession, authenticatorId: string) =>
  (await chrome.send("WebAuthn.getCredentials", { authenticatorId }))
    .credentials

/**
 * Gives this page's browser Face ID, as Chrome plays it for tests: it makes real keys and signs with them,
 * and the "face" is always the right one. Everything else is what Chrome does on a phone.
 * @param keys What the phone has already.
 */
export async function addFaceId(
  page: Page,
  keys: Awaited<ReturnType<typeof keysOf>> = [],
) {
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
  for (const credential of keys)
    await chrome.send("WebAuthn.addCredential", { authenticatorId, credential })
  return {
    /** The keys that this phone has. */
    keys: () => keysOf(chrome, authenticatorId),
    /** Somebody else looks at the phone from now on, or its owner again. */
    seesOwner: (isUserVerified: boolean) =>
      chrome.send("WebAuthn.setUserVerified", {
        authenticatorId,
        isUserVerified,
      }),
  }
}

/** In Me, where Face ID stands with whether it is on. */
export const faceIdRow = (page: Page) =>
  page.getByRole("link", { name: "بصمة الوجه أو الإصبع" })

/**
 * Turns Face ID on in Me. They have to approve it, also if they have just signed up: only the page that
 * they signed up in can do without, and this one is loaded anew.
 */
export async function turnFaceIdOn(page: Page) {
  await page.goto("/me")
  await faceIdRow(page).tap()
  await page.getByRole("button", { name: "تفعيل" }).tap()
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(
    "اكتب رقمك السري",
  )
  await tapPin(page)
  await expect(faceIdRow(page)).toContainText("مفعّلة")
  await expect(faceIdRow(page)).not.toContainText("غير")
}

/**
 * The next time the phone asks, nobody looks at it yet.
 * @returns Lets the owner look, whether the app still wants to know or not.
 */
export async function holdNextQuestion(page: Page) {
  await page.evaluate(() => {
    const { credentials } = navigator
    const get = credentials.get.bind(credentials)
    credentials.get = async (options) => {
      credentials.get = get
      await new Promise((resolve) => {
        addEventListener("owner-looks", resolve, { once: true })
      })
      return get(options) // if the app has closed it meanwhile, Chrome says so here
    }
  })
  return () => page.evaluate(() => dispatchEvent(new Event("owner-looks")))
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
