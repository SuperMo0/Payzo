import { expect } from "@playwright/test"
import { test } from "../customer.ts"

const TABS = [
  {
    tab: "الدفع",
    path: "/pay",
    title: "الدفع",
    says: "لا يمكنك الدفع من هنا بعد",
  },
  {
    tab: "مسح",
    path: "/scan",
    title: "مسح الرمز",
    says: "لا يمكنك المسح بعد",
  },
  {
    tab: "الحركات",
    path: "/activity",
    title: "الحركات",
    says: "لا توجد حركات بعد",
  },
  { tab: "ملفي", path: "/me", title: "ملفي", says: "اللغة" },
]

test("the five tabs open their screens", async ({ page }) => {
  await page.goto("/")
  const tabs = page.getByRole("navigation")
  await expect(tabs.getByRole("link")).toHaveCount(5)
  await expect(tabs.getByRole("link", { name: "الرئيسية" })).toHaveAttribute(
    "aria-current",
    "page",
  )

  for (const { tab, path, title, says } of TABS) {
    await tabs.getByRole("link", { name: tab }).tap()

    await expect(page).toHaveURL(path)
    await expect(page).toHaveTitle(`${title} · بايزو`)
    await expect(
      page.getByRole("heading", { name: title, level: 1 }),
    ).toBeVisible()
    await expect(page.getByText(says, { exact: true })).toBeVisible()
    await expect(tabs.locator("[aria-current=page]")).toHaveText(tab)
    // A keyboard or a screen reader carries on from the new screen, not from the tab.
    await expect(page.getByRole("main")).toBeFocused()
  }

  await page.goBack()
  await expect(page).toHaveURL("/activity")
  await tabs.getByRole("link", { name: "الرئيسية" }).tap()
  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible()
  await expect(page).toHaveTitle("بايزو")
})

test("a tab's own address opens it", async ({ page }) => {
  for (const { path, title } of TABS) {
    await page.goto(path)
    await expect(
      page.getByRole("heading", { name: title, level: 1 }),
    ).toBeVisible()
  }
})

test("an address that leads nowhere says so, and offers the way home", async ({
  page,
}) => {
  await page.goto("/pay/an-old-link")

  await expect(
    page.getByRole("heading", { name: "هذه الصفحة غير موجودة", level: 1 }),
  ).toBeVisible()
  await expect(page).toHaveTitle("هذه الصفحة غير موجودة · بايزو")
  await page.getByRole("link", { name: "إلى الرئيسية" }).tap()

  await expect(page).toHaveURL("/")
  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible()
})
