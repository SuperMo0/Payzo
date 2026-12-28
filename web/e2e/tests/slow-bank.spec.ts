import { expect } from "@playwright/test"
import { tapPin } from "../customer.ts"
import {
  balanceOf,
  endsWith,
  tellBankOf,
  test,
  title,
  upToPin,
  withBank,
} from "../paying.ts"

// The bank gets to the payment only after more than a minute. By then Payzo asks once a minute, so without a word of the bank the person would
// look at "checking" until two minutes are over.
test("a payment at a slow bank ends seconds after the bank has booked it, because the bank says so", async ({
  page,
  other,
}) => {
  test.setTimeout(180_000)
  const me = await withBank(page)
  await upToPin(page, other, "1000")
  tellBankOf(me, { waitsSeconds: 65 })

  await tapPin(page)
  const paidAt = Date.now()
  const passed = () => (Date.now() - paidAt) / 1000

  await expect(title(page)).toHaveText("ما زلنا نسأل البنك", {
    timeout: 20_000,
  })
  await page.waitForTimeout((60 - passed()) * 1000)
  await expect(title(page)).toHaveText("ما زلنا نسأل البنك")
  await endsWith(page, /^وصلت!?$/, 60_000)

  expect(passed()).toBeGreaterThan(64)
  expect(passed()).toBeLessThan(90)
  expect(await balanceOf(page)).toBe(24_900_000)
})
