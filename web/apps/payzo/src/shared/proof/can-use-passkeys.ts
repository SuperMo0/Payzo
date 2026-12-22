/**
 * Whether this phone can check a person with Face ID, a fingerprint or its own code, and lets this
 * browser ask for it. A browser inside another app often can't.
 */
export async function canUsePasskeys() {
  if (!("PublicKeyCredential" in window)) return false
  try {
    return await PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable()
  } catch {
    return false
  }
}
