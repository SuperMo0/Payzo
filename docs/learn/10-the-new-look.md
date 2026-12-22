# 10. The new look

Ticket [#84](https://github.com/SuperMo0/Payzo/issues/84)

## What it does

Every screen of the app looks new. The ground is light blue with soft light at the top, or night blue in the dark version. Words are night blue. Orange marks one thing on a screen, such as the button to go on. The logo is **زو**, the last two letters of بايزو: two people, and the dot that goes from one to the other. On Home it stands there in 3D.

What the screens do stayed the same. The picture you see before you sign up, the round place for Scan in the bar, and the large movements come with the next ticket, #85.

## Where things are

| Place | What is in it |
| --- | --- |
| `web/packages/ui/src/tokens.css` | Every colour, size, corner and shadow, each with a name. |
| `web/packages/ui/src` | The parts that screens are made of: buttons, panels, the PIN pad, the bar. |
| `web/packages/ui/src/logo` | The drawing of the logo, and the four pictures of it in 3D. |
| `web/apps/payzo/src/shared/top-row.tsx` | The first row of every screen. |
| `web/gallery` | Shows every part on its own. Open it with `pnpm gallery` in `web/`. |
| [`docs/brand`](../brand/README.md) | How to use the logo and the colours. |

## Ideas worth knowing

**A change in one place, if you prepared it.** Buttons never said "orange" or "20 pixels". They said `brand` and `button`, and one file knew what that means. So most of the new colours arrived on every screen by changing that one file. What names can't do is arrange a screen: where the title stands, and how large the panel is, had to be thought about again for each one.

**One signal.** If everything on a screen is loud, nothing is. So orange is used for one thing, and the rest has to do without it. On the lock screen that led to a decision: the button for Face ID is night blue, because the digits of the PIN become orange balls while you type.

**A list of who reads what on what.** Can you read these words on that ground? There is a formula for it, the *contrast*, and for normal text it should be at least 4.5 to 1. A test reads all our colours and works it out for each pair that we use, on light and on dark. An orange button on light blue has only 2.3 to 1. It is allowed, because its words have 5.3 to 1 and show where it is. The reason stands beside that pair in the test.

**One typeface, half the size.** We had two typefaces in six files, together 78 kB. Now there is one in four files, 37 kB. An Arabic screen fetches only two of them. The first screen also has the word "English" on it, and for that one word a phone would have to fetch a third file. So the seven letters of that word went into the Arabic files. The other way round this doesn't work: Arabic letters join, and letters that join have to come from the same file.

**A picture may be late, but nothing may jump.** The logo in 3D weighs as much as a whole typeface. So the words come first. Until the picture is here, the flat logo stands in exactly the same place, and if it never comes, the flat one stays. The room for it is reserved from the start. Otherwise your finger is on its way to a button and the button moves.

**Old phones get another file.** AVIF is a new kind of picture and very small. A phone that can't show it gets WebP, which is about twice as large. The browser chooses by itself, from a list in the page. The phone keeps only the small one for when there is no internet.

**Two classes that contradict each other.** A button says "20 pixels round", and a place that uses it says "28". Which one counts? In CSS, that depends on the order in a file that nobody looks at. A small helper, `cn`, throws the first one away, so the last one always wins. But it knew only the usual names and not ours, such as `rounded-panel`. Now it learns our names while the app is built, and forgets the ones we don't use. That also made the first screen 2 kB lighter.

**A sign for the eye, a word for the ear.** Beside an amount stands `ل.س`, because it is short and leaves the number large. But a screen reader would spell it: "lam, dot, sin". So it doesn't get to hear the sign. It hears "1,500 ليرة", which nobody sees. That word is part of the style and not of the text, so whoever copies the amount doesn't copy it too.

**The space under a keyboard isn't yours.** On the screen for your phone number, half of the page is empty. That is on purpose: the phone's keyboard comes up exactly there. The button has to stay above it.

## How we know it works

- **Every screen, in every version.** The tests open all screens in Arabic and English, light and dark, on a phone only 320 pixels wide, and with text twice as large. They check that nothing sticks out and that everything can be read.
- **Orange once.** A test counts the orange places on each screen. More than one is a mistake.
- **A ring you can see.** Whoever uses a keyboard finds their place by the ring around it. A test compares its colour with what it touches. Before that, one ring was night blue on night blue, and no test had noticed: they only checked that nothing lay over the place.
- **Really our letters.** The browser can say which typeface each letter came from. A test asks it, so that no word quietly falls back to another one.
- **Nothing jumps.** A test holds the pictures back, measures where the title is, lets them go and measures again.
- **The logo's files** are made again from the drawing and compared, so none of them can be old.
- **The bank's page looks like another place.** It has a white ground and other letters, and a test checks that.

A program can't say whether a screen is calm, or poor. For that, pictures of every screen went to the person who decides.

## Try it yourself

- In `tokens.css`, change `--paper` and run `pnpm gallery`. Then run `pnpm test:unit`. Which pairs can't be read any more?
- In `drawing.ts`, move the dot and run `pnpm brand`. How many files changed?
- Give a second button on any screen no `variant`. Which test finds it?
- Open the app in Chrome, choose a slow connection in the developer tools, and reload Home. Watch the logo.
- Set the text size of your phone to the largest. Which words grow, and which stop?
