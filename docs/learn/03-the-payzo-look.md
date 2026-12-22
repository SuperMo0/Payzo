# 3. The Payzo look

Ticket [#27](https://github.com/SuperMo0/Payzo/issues/27)

## What it does

The app now looks like Payzo. It has five tabs (Home, Pay, Scan, Activity and Me), works in Arabic and English, and has a light and a dark theme. In **Me** you choose the language, the digits (123 or ١٢٣) and the theme, and the phone remembers them. Tabs that aren't built yet say so.

Most of the work is behind that: a box of ready-made parts, such as buttons, sheets, a keypad and a PIN pad. Later screens are put together from them, so they look and behave alike without anyone trying.

## Where things are

| Place | What is in it |
| --- | --- |
| `web/packages/ui` | The parts and the look. All three Payzo apps will use them. |
| `web/gallery` | A page that shows every part on its own. Open it with `pnpm gallery` in `web/`. |
| `web/apps/payzo` | The app itself, which uses the parts. |

## Ideas worth knowing

**Named values.** Nobody writes "orange" as `#f26a21` in a button. The button asks for `brand`, and one file, `tokens.css`, says what `brand` is on a light and on a dark screen. Change it there and every button in every app changes.

**Right to left is more than text.** In Arabic the whole screen is a mirror image: the first tab is on the right, and a "back" arrow points right. So we never say "left" or "right". We say "start" and "end", and the browser works out which side that is. Numbers are the exception: +963 944 123 456 runs from left to right in Arabic too, and has to be protected, or its parts can swap places.

**No flash.** If you chose dark, a white screen must not appear first. The app is too big to wait for, so a very small script runs before anything is drawn and sets the language, direction and theme. It is a file of its own, because the browser is told to ignore scripts written into the page. That stops an attacker who slips one in.

**Don't trust what is stored.** The choices are kept on the phone, where an old version or a curious person may have left nonsense. The app checks each one when it reads it. What makes no sense is replaced by the usual choice, and the app still opens.

**Amounts are pieces of text.** The server sends 125050, which means 1,250.50 lira: a whole number of hundredths. The app only cuts it into pieces and adds commas. It never calculates with it, because computers make tiny mistakes with fractions, and with money no mistake is tiny.

**The PIN never touches the page.** The PIN pad keeps the digits in its own memory. The page, and a screen reader, only learn how many there are.

**Fonts on a diet.** A full Arabic font is large for a slow connection. Ours are cut down to the letters we need, 8 to 21 KB each, and an Arabic screen doesn't fetch the English ones.

## How we know it works

Some mistakes are easy to make and hard to see, so a check fails when someone makes them:

- **Hard to read.** A test calculates the contrast of every pair of colours, in both themes, with the formula of the web's accessibility standard.
- **Wrong in Arabic.** The code checker refuses styles that say left or right.
- **Shut out.** A tool called axe looks at every part and every tab in both languages and themes. It finds, for example, a button without a name for a screen reader. The tests also double the text size and check that nothing is cut off.

A program can't judge whether a screen is pleasant or an Arabic sentence sounds natural. People still have to look.

## Try it yourself

- In `tokens.css`, change `--orange-500` to a green and run `pnpm gallery`. How much changed?
- Make `--muted` paler and run `pnpm test:unit`. Which pairs fail?
- In the gallery, switch to Arabic and watch the list's arrow. Then find the line in `styles.css` that turns it.
- Open the app, choose dark in **Me**, and reload. Do you see any white?
