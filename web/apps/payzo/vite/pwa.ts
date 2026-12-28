import { createHash } from "node:crypto"
import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import { VitePWA } from "vite-plugin-pwa"

const app = resolve(import.meta.dirname, "..")
const PAGE = "index.html"

const hash = (file: string, form: "hex" | "base64") =>
  createHash("sha256")
    .update(readFileSync(resolve(app, file)))
    .digest(form)

/**
 * An icon in `public/`. Its address changes with what is in it, because a phone that has the app only
 * fetches an icon again when the address is new.
 */
const icon = (file: string, size: number, purpose?: "maskable") => ({
  src: `/${file}?${hash(`public/${file}`, "hex").slice(0, 8)}`,
  type: "image/png",
  sizes: `${size}x${size}`,
  purpose,
})

/**
 * Makes the built app one that a phone can install and open without internet: it adds
 * `manifest.webmanifest`, and `sw.js` from src/service-worker with the list of the files it keeps.
 */
export const pwa = () =>
  VitePWA({
    manifest: {
      id: "/",
      name: "بايزو",
      short_name: "بايزو",
      description: "ادفع واستلم بالليرة، من حسابك في البنك وإليه مباشرةً.",
      lang: "ar",
      dir: "rtl",
      start_url: "/",
      scope: "/",
      display: "standalone",
      // While the app opens. After that, its own theme decides.
      background_color: "#d3deff",
      theme_color: "#d3deff",
      icons: [
        icon("icon-192.png", 192),
        icon("icon-512.png", 512),
        icon("icon-maskable-512.png", 512, "maskable"),
      ],
    },

    strategies: "injectManifest",
    srcDir: "src/service-worker",
    filename: "sw.ts",
    // src/shared/releases registers it, once the first screen is done.
    injectRegister: false,
    registerType: "autoUpdate",
    // The phone fetches the icons by itself.
    includeManifestIcons: false,
    injectManifest: {
      rollupFormat: "iife",
      // Everything a screen can need. What is of no use without a connection stays out: the guide to
      // add the app, telemetry, the small message about money that arrives, the first screen and the sign-in, linking a bank or changing something about an account,
      // changing the PIN or Face ID, the page for notifications and receipts, the camera, drawing my code, and the way to a payment. The lock screen stays in, because it is the first screen after
      // five minutes. So does the screen that takes the PIN for a payment: whoever loses the connection there and opens the
      // app again has to read that nobody knows yet whether it was sent. `pnpm size` has a limit for the whole, with the same
      // names in `.size-limit.json`.
      // Of the pictures only the logo in 3D, which stands on Home. Not its WebP copy for old phones, which is
      // twice as large, and not the money around the logo on the first screen.
      globPatterns: [
        "**/*.{html,js,css,woff2}",
        "assets/{letters,ball}-{light,dark}-*.avif",
      ],
      globIgnores: [
        "**/{install-guide,telemetry}-*",
        "**/{arrival-message,ReactStore,useSwipeDismiss}-*", // the small message about money, which comes only with a connection
        "**/{first-screen,welcome,sign-in,steps,use-steps,received-code,code,age,too-young,new-pin,choose-pin,approval-pad,passkeys,can-use-passkeys,me_.pin,me_.face-id,me_.notifications,use-countdown,useControlled,approval,approvalResponse.zod}-*",
        "**/pin-????????.js", // the step of the sign-in, and not the `pin-pad` of the lock screen
        "**/{link,bank-link,me_.account}[-.]*",
        "**/{banks,bank-links,finish-link,words}-*",
        "**/{pay_.phone,pay_.amount,pay_.again,pay_.note}[-.]*",
        "**/{scanner,qr-reader,my-code,use-picture,use-document-visibility}-*", // the camera with what reads its codes, and what draws my own
        "**/{step-words,amount-screen,choose-account,same-payment,receipt-sheet,sheet,confirm-dialog,DialogViewport}-*",
      ],
      manifestTransforms: [
        // With its fingerprint, a page of another release is never kept with these files.
        (entries) => ({
          manifest: entries.map((entry) =>
            entry.url === PAGE
              ? {
                  ...entry,
                  integrity: `sha256-${hash(`dist/${PAGE}`, "base64")}`,
                }
              : entry,
          ),
        }),
      ],
    },
  })
