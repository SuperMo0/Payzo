import { devices, expect, type Page } from "@playwright/test"
import {
  expectAccessible,
  expectFits,
  expectFocusInSight,
  expectOneSignal,
  LOOKS,
  SCREENS,
} from "../accessibility.ts"
import { refuse, throughSignIn } from "../customer.ts"
import { addFaceId } from "../passkeys.ts"
import { openAndKeep, test } from "../release-server.ts"

// A small, cheap phone.
test.use({
  viewport: { width: 360, height: 640 },
  contextOptions: { reducedMotion: "reduce" },
})

const choose = (page: Page, look: (typeof LOOKS)[number]) =>
  page.addInitScript((settings) => {
    localStorage.setItem("payzo.preferences", settings)
  }, JSON.stringify(look))

for (const look of LOOKS) {
  const name = `${look.language}, ${look.theme}`

  test(`every screen is accessible and fits: ${name}`, async ({ page }) => {
    test.slow() // there are many
    await choose(page, look)
    await addFaceId(page) // so the screen for it has its buttons
    for (const path of SCREENS) {
      await test.step(path, async () => {
        await page.goto(path)
        await page.getByRole("heading", { level: 1 }).waitFor()
        await expectOneSignal(page)
        await expectAccessible(page)
        await expectFits(page)
      })
    }
    // The phone remembers when it was last used. The server, which would know better, doesn't answer.
    await page.route("**/api/v1/session", (route) => route.abort())
    for (const [name, usedAt, hasPasskey, path] of [
      ["the lock screen", 0, false, "/"],
      ["the lock screen with Face ID", 0, true, "/"],
      ["an approval with Face ID", Date.now(), true, "/me/pin"],
      ["turning Face ID off", Date.now(), true, "/me/face-id"],
    ] as const) {
      await test.step(name, async () => {
        await page.evaluate((here) => {
          localStorage.setItem("payzo.signed-in-here", here)
        }, JSON.stringify({ usedAt, hasPasskey }))
        await page.goto(path)
        await page.getByRole("heading", { level: 1 }).waitFor()
        await expectOneSignal(page)
        await expectAccessible(page)
        await expectFits(page)
      })
    }
    await test.step("a moment before it locks", async () => {
      await page.evaluate((usedAt) => {
        localStorage.setItem(
          "payzo.signed-in-here",
          JSON.stringify({ usedAt, hasPasskey: false }),
        )
      }, Date.now() - 275_000)
      // The keys that move the focus count as use. As long as the server doesn't hear of it, the notice stays.
      await page.route("**/api/v1/session/activity", (route) => route.abort())
      await page.goto("/me")
      await page.getByRole("status").getByRole("button").waitFor()
      await expectFocusInSight(page)
      await expectAccessible(page)
      await expectFits(page)
    })
    await page.unroute("**/api/v1/session/activity")
    await page.unroute("**/api/v1/session")
    await test.step("an error", async () => {
      await page.route("**/api/v1/welcome", (route) => route.abort())
      await page.goto("/")
      await page.getByRole("alert").waitFor()
      await expect(page.getByRole("heading", { level: 1 })).toHaveCount(1)
      await expectAccessible(page)
      await expectFits(page)
    })
  })

  test(`every step of the sign-in is accessible and fits: ${name}`, async ({
    page,
  }) => {
    await choose(page, look)
    await page.context().clearCookies()
    await test.step("the way around a limit", async () => {
      await page.route("**/api/v1/sign-in/code", (route) =>
        refuse(route, 429, "too-many-codes", 3000),
      )
      await page.goto("/sign-in")
      await page.getByRole("textbox").fill("0944123456")
      await page.keyboard.press("Enter")
      await expect(page.getByRole("textbox")).toHaveCount(2)
      await expectAccessible(page)
      await expectFits(page)
      await expectFocusInSight(page)
      await page.unrouteAll()
    })
    await throughSignIn(page, async (screen) => {
      await test.step(screen, async () => {
        await expectOneSignal(page)
        if (screen === "/welcome") await expectFocusInSight(page)
        await expectAccessible(page)
        await expectFits(page)
      })
    })
  })
}

test.describe("on an iPhone", () => {
  test.use({ userAgent: devices["iPhone 15"].userAgent })

  for (const { language, theme } of LOOKS) {
    test(`installing, updating and being offline are accessible: ${language}, ${theme}`, async ({
      page,
      server,
    }) => {
      await page.addInitScript((settings) => {
        localStorage.setItem("payzo.preferences", settings)
      }, JSON.stringify({ language, theme }))
      const offer = page.locator("[data-slot=card]").getByRole("button")

      await test.step("the offer to add the app, and its guide", async () => {
        await openAndKeep(page, server.url)
        await expect(offer).toHaveCount(2)
        await expectFocusInSight(page)
        await expectAccessible(page)
        await expectFits(page)
        await offer.last().tap()
        await expect(page.getByRole("listitem")).toHaveCount(3)
        await expectAccessible(page)
        await expectFits(page)
      })
      await test.step("a new release", async () => {
        const buttons = page.getByRole("status").getByRole("button")
        await page.goto(`${server.url}/me`)
        await page.getByRole("heading", { level: 1 }).waitFor()
        server.release = "next"
        const other = await page.context().newPage()
        await other.goto(server.url) // brings the new release to the phone
        await expect(buttons).toHaveCount(2)
        await other.close()
        await expectFocusInSight(page)
        await expectAccessible(page)
        await expectFits(page)
      })
      await test.step("no internet", async () => {
        server.reachable = false
        await page.goto(server.url)
        await page.getByRole("alert").waitFor()
        await expect(page.locator("[role=status]:not(:empty)")).toHaveCount(1)
        await expectAccessible(page)
        await expectFits(page)
      })
      await test.step("inside another app", async () => {
        server.reachable = true
        await page.addInitScript(() => {
          Reflect.deleteProperty(Navigator.prototype, "serviceWorker")
          localStorage.removeItem("payzo.install-offer")
        })
        await page.goto(server.url)
        await offer.last().tap()
        await page.getByRole("dialog").getByText("localhost").waitFor()
        await expectAccessible(page)
        await expectFits(page)
      })
    })
  }
})
