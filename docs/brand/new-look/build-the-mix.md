# Build the new look of Payzo

This page is for whoever builds the new look into the repository. You don't need to know the talks before it. The owner has chosen this version, with coins and a note on the first screen.

**What to look at**

| What | Where |
| --- | --- |
| The sketch: tap through it, every moment has a button | `sketch.html` |
| All screens as pictures | `pictures/` |
| Pictures and their sources | `build/`, and `docs/brand` for the logo |

The sketch is one HTML file without a library. It shows how things look and move. **It isn't code to copy into the app:** the app keeps its React components, its tests and its rules (`AGENTS.md`, `docs/agents/engineering.md`, `docs/agents/money.md`).

All sizes are in CSS pixels on a phone 390 px wide, unless a line says otherwise. Two colours with a slash mean light / dark.

## 1. The rules of the look

1. **Light blue leads.** It's the ground, the cards, the fields and the keys. In the dark version, night blue takes its place.
2. **Night blue is for words, the bar at the bottom and structure.**
3. **Orange marks one thing on a screen:** the main action, or the one fact that counts. Never a card, never decoration, never two orange buttons side by side. Scan in the bar is always orange, and so is one part of the logo: the dot where it's flat, and the ز where it's in 3D.
4. **Only the page after sending is filled with orange.** Money that arrives is light blue, with an orange sign.
5. **Everything round means something at first sight:** Scan, the dots of a PIN, a check, an arrow that comes in, the money ball. No letter in a circle, and no picture or colour for a person. **People are their full names,** large.
6. **Flat.** No shine, no thick edges, almost no shadow. The logo is the only 3D object: on the first screen, and smaller on Home. The first screen has a few small things around it.
7. **It's rich because of** space, very large type, light, small movements and the logo.

## 2. Colours

Put these into `web/packages/ui/src/tokens.css`. The names are the ones that exist, plus those marked **new**. The contrasts are computed for all pairs in the table below, and the lowest one counts.

| Name | Light | Dark | For |
| --- | --- | --- | --- |
| `paper` | `#D3DEFF` | `#141B4D` | The ground |
| `glow` **new** | `#E9EFFF` | `#222D74` | Soft light at the top of the ground |
| `surface` | `#EFF3FF` | `#212B6E` | Cards, panels, keys, round-cornered buttons in the top row |
| `raised` | `#DCE5FF` | `#2D3888` | Fields and small tiles on a card |
| `surface-strong` | `#BFCEFC` | `#3B48A4` | Quiet buttons on the ground, a pressed key |
| `ink` | `#141B4D` | `#EDF2FF` | Words |
| `muted` | `#3A4585` | `#B9C6FF` | Quiet words |
| `line` | `#141B4D17` | `#EDF2FF1F` | Hairlines |
| `line-strong` | `#5F6CB0` | `#8593EA` | Edges that must be seen, such as an empty PIN dot |
| `structure` **new** | `#141B4D` | `#252F7C` | The bar, the lower half of the first screen |
| `on-structure` **new** | `#EDF2FF` | `#EDF2FF` | Words on it |
| `on-structure-quiet` **new** | `#B9C6FF` | `#B9C6FF` | Quiet words and icons on it |
| `brand` | `#F26A21` | `#F26A21` | The one signal |
| `on-brand` | `#141B4D` | `#141B4D` | Words on orange. Never white |
| `brand-text` | `#8F2E00` | `#FFB489` | Orange words, rarely |
| `brand-soft` | `#FFE9DC` | `#403E72` | Behind `brand-text` |
| `brand-strong` / `on-brand-strong` | `#C2470A` / `#FFFFFF` | the same | Only where white on orange can't be avoided |
| `receipt` **new** | `#FFE9DC` | `#FFE9DC` | The details on the orange page, with `#141B4D` words in both themes |
| `strong` / `on-strong` **new** | `#141B4D` / `#EDF2FF` | `#DCE5FF` / `#141B4D` | "Done", the chosen part of a switch, the small message at the top |
| `success`, `success-soft` | `#0B5A30`, `#CFF0DD` | `#7FDDA6`, `#123A4A` | Status |
| `warning`, `warning-soft` | `#6A4700`, `#FFE9B0` | `#F5CC5F`, `#3A3350` | Status |
| `danger`, `danger-soft` | `#A00B36`, `#FFDDE4` | `#FFA3B5`, `#4A1B4A` | Errors |
| `danger-strong` | `#A90F3C` | `#D3265A` | A button that can't be undone, with white words |

- The ground is `radial-gradient(120% 56% at 50% 0, var(--glow), transparent), var(--paper)`.
- `control` keeps its meaning: `surface-strong` on the ground, `raised` on a `panel`.
- Orange balls (Scan, PIN dots, the money): `radial-gradient(circle at 36% 28%, #FF9A5F, #F26A21 58%, #E45C14)`.
- Night ball with the check: `radial-gradient(circle at 36% 28%, #33409C, #1C2561 62%, #141B4D)`.

**Lowest contrasts** (light / dark, with the ground, cards and fields): `ink` 10.4 / 7.1, `muted` 5.7 / 4.8, `on-brand` 5.3, `brand-text` 6.1 / 5.6, status 6.0 / 5.5, `line-strong` 3.7 / 3.6, `on-structure-quiet` 9.7 / 7.1. An orange button has only 2.3 to 1 against the light ground. WCAG allows that, because its words (5.3 to 1) show where it is. Add the new pairs to `tests/contrast.test.ts`, and write that reason there, as the test does today for `brand` on `surface`.

Also change: the page's `theme-color`, and `background_color` and `theme_color` in `web/apps/payzo/vite/pwa.ts`, to `#D3DEFF`.

## 3. Letters

**Readex Pro for everything,** in weights 500 (text) and 700 (names, amounts, headings, buttons). IBM Plex Sans Arabic goes.

| Files, with the letters of `scripts/fonts.sh` | Size |
| --- | --- |
| Arabic 500 and 700, needed on the first screen | 10.4 + 10.2 = **20.6 kB** (limit: 30 kB) |
| Latin 500 and 700, loaded when needed | about 17.4 kB |
| All four, against the six of today | **38 kB instead of 78 kB** |

`.size-limit.json` counts `heading-arabic-600` and `text-arabic-400`: change those names.

Readex Pro has no digits of equal width, so a counting number changes its width. Give it a fixed box while it counts.

| What | Size, weight | Line | Spacing |
| --- | --- | --- | --- |
| Amount while typing | up to 94, 700 (`min(24cqw, 13cqh)`, at least 52) | 1.0 | −0.05em |
| Balance on Home | up to 69, 700 (17.6cqw) | 1.05 | −0.045em |
| "وصلت!" on the sent page | up to 86, 700 | 1.16 | −0.05em |
| Name on "money arrives" | up to 52, 700 | 1.3 | −0.025em |
| Name of the person you pay | up to 37, 700 | 1.32 | −0.02em |
| Name in the list of people | 19, 700, with `lama@payzo` at 14 below | 1.4 | 0 |
| Name in recent payments | 17.5, 700, with the time at 13.5 below | 1.45 | 0 |
| Title of a screen | 20, 700 | 1.35 | 0 |
| Buttons | 17.5, 700 | 1.2 | 0 |
| Text | 15 to 16.5, 500 | 1.5 to 1.6 | 0 |
| Labels in the bar | 12, 500; the current one 700 | 1.2 | 0 |

**Long amounts** get smaller in steps: 5 characters 100%, 6 characters 90%, 7 characters 76%, up to 9 characters 62%, more 54%. The largest amount of the spec has to fit at 320 px.

`ل.س`, or `SYP` in English, stands beside an amount at 22 to 28% of its size, weight 500.

**`lama@payzo` and account numbers are written from left to right,** also in Arabic text: `<bdi dir="ltr">`. A name is never cut off.

## 4. Corners, space and shadows

- Corners: panels and cards 28, sheets 32 at the top, buttons 20, keys 20, fields inside a card 21, small tiles 34% of their size (46 px → 16), the bar 25 at the top. They replace `radius` 8/12/20.
- Space: 12 at the sides, 8 between keys and between cards, 18 beside the title, 14 to 20 between blocks.
- Buttons are 58 high, Send and Receive 62, keys 46 to 72 (8.3% of the height), rows 60 to 72. Nothing you tap is smaller than 44.
- Shadows: only the small message at the top has one, `0 18px 34px -14px #0D123899`. Everything else is told apart by its colour.

## 5. The seat: a ball in the edge of a panel

It's the one shape of the brand, and it's used **only where something lands**: Scan in the bar, the first screen, sent, and money arrives.

- For a ball with the diameter `b`: the hole has the radius 0.6b, its centre is 0.06b below the panel's edge, and its two shoulders have the radius 0.22b. The ball's top is 0.44b above the edge.
- Shape: `web/packages/ui/src/seat.svg`, which the class `seat` uses as a mask. The sketch cuts a hole out of the whole panel instead, with `mask-composite: exclude`.
- **A trap:** where the panel's edge falls between two pixels, a hole that is cut out leaves a thin line across it. The sketch hides that by cutting off the first pixel. The app draws only what is left of the panel, so there is nothing that could stay. `home.spec.ts` looks at it with four pixel ratios, also 2.625, where the line was strongest.
- Sizes of `b`: bar 60, sent and money arrives `min(112px, 29cqw, 14cqh)`, first screen `min(73cqw, 76cqh)` of the room that the words leave (`stage.css`).
- In forced colours (high contrast on Windows), the panel needs a border.

## 6. Screens

The bar has five places: Home, Pay, Scan, Activity, Me. "أموال تجريبية / Test money" is on every screen.

### First screen

A light blue ball sits in a giant seat, and the logo stands on it as a 3D object. The lower half is night blue: "من يدك إلى يدهم.", one sentence that ends with **"في ثوانٍ" ("in seconds"), which has to stay**, the orange button, "لديّ حساب", and the note about test money.

**The first screen is the bar, five times as large.** When somebody presses Start, it shrinks until it is the bar, and the ball becomes Scan (section 7). In the app, the sign-in lies between the two. So the bar stays there during the steps, empty, with the logo on its small ball. When the person is in, the ball turns orange and becomes Scan, the other places appear, and the logo goes up to Home.

Around the ball are five small things: a note and four coins, together **18.6 kB** as AVIF.

Places as parts of the ball's size `B`, from its middle (x to the right, y down), and the width. They are in `stage.css`:

| Picture | x, y, width |
| --- | --- |
| `note`, turned −4° | −.443, −.44, .46 |
| `coin-orange` | .47, .33, .35 |
| `coin-sky`, turned 6° | .53, −.40, .27 |
| `coin-light`, −8°, blurred 1.2 px, behind the ball | .14, −.77, .16 |
| `coin-night`, turned 8° | −.585, −.02, .17 |

- They are decoration: `alt=""`, `pointer-events: none`, never behind words, never under a button.
- The far one is hidden when the screen is lower than 760 px (830 px in English, because the title has two lines). The others keep their places on every phone, because they are parts of the ball, and the ball gets smaller with the room.
- In the app they float for three seconds and then rest. People must be able to stop what moves by itself for longer than five seconds (WCAG 2.2.2).
- They load **after** the text. If they are late or fail, the screen is complete without them.

### Home

From top to bottom: a tile with the "me" sign and "أهلاً رامي", the logo (its height is `clamp(96px, 100cqh − 596px, 56cqw)`), the balance, "رصيدك في بنك الياسمين، الآن" with the eye that hides it, **Send (orange) and Receive (quiet)**, then recent payments.

- Payzo never holds money. So it's always "your balance at Yasmin Bank, now", read from the bank, and never "your Payzo balance" or "wallet".
- **A row:** a tile with a sign, the name, the time, the amount. The signs: arrow out (sent), arrow in (received), shop (a shop). Received amounts have a `+` and stand on a `raised` tile, sent ones have a `−`.
- **At 320 px,** the first two payments have to be clear of Scan. Test it: at 320 × 568 the second one ends 7 px above it.

### Send to whom?

**Three cards that look alike:** phone number (`0944 123 456`), Payzo name (`sara@payzo`), bank account ("any bank"). Below them, the people paid before as calm rows: the full name and `lama@payzo`, or the bank and account number if that's how they were paid. Scanning is one tap away in the bar.

### Finding the person

One panel with a switch for the three ways, the typed value in large type, and the answer below it. The keys are below the panel, and the main button is at the bottom. Nothing jumps when the state changes.

| Way | What people type | Keyboard |
| --- | --- | --- |
| Phone number | A Syrian mobile number, with or without the 0. The empty places are shown as dots | Our keypad, with "paste" |
| Payzo name | Only the part before `@payzo`, which is always visible | The phone's own keyboard. The letters in the sketch stand in for it |
| Bank account | First the bank from a list, then the number | Our keypad, with "paste" |

Use one real `<input>` with a label for each way, `dir="ltr"`, and the right `inputmode`. The server checks the number. With many banks, the list needs a search field.

| State | What the app says | Main button |
| --- | --- | --- |
| Empty | What belongs here, such as "رقم سوري يبدأ بـ 09" | Off |
| Asking | "نبحث" or "نسأل بنك بردى", with three jumping dots | Off |
| **Found** | **The full name, as large as possible,** and "هل هذا من تقصده؟" | متابعة |
| Not on Payzo yet (phone) | "ليس على بايزو بعد". This is **not an error.** It offers an invitation, or paying a bank account | أرسل دعوة |
| Wrong number | What to correct: it must start with 09, or how many digits are missing | Off |
| No such name | "لا أحد باسم hasan@payzo. تأكد من كل حرف." | Off |
| No such account | "لا يوجد حساب بهذا الرقم في بنك بردى. راجع الأرقام." | Off |
| **The bank doesn't tell the name** | "لا نعرف الاسم". It asks to read the number once more. This will be common with real banks | الرقم صحيح، تابع |

A press on a button that is off says what's missing. Every answer is read out by a screen reader.

### Amount

"إلى" and the full name, `lama@payzo`, the amount, and the account it comes from with its balance (tap to change it). The keypad has a decimal point. Too much money is said at once, below the amount.

### PIN

The same panel, so only the lower half changes: name, amount, "من حسابك في بنك الياسمين", "بلا رسوم", and six places for the PIN. A full place is an orange ball. The free key starts Face ID. The digits never get into the page, as in today's `PinPad`.

### Sent

The orange page. In the seat is the night blue ball with a check. Then "وصلت!", the amount, and a receipt: to whom, from which account, when, payment number. Buttons: "تم" (`strong`) and "مشاركة الإيصال" (quiet). **This page is only for money that has arrived.** Other endings need pages of their own (section 10).

### Receive

A card with my QR code, my name and `rami@payzo`. Share is orange, "copy name" is quiet. In the sketch, the code is made of dots with the logo in the middle. ZXing reads it, OpenCV doesn't. So test it with the cameras of several cheap phones, and use squares if one of them fails.

### Money arrives

The same page as "sent", in light blue. In the seat is the orange ball with an arrow down. Then "وصلتك من" and the sender's full name, `yazan@payzo`, the amount with a `+`, and to which of my accounts, when, and the payment number.

- **Neither side sees the other's bank** (spec, "Names and privacy"). It's not on this page, not in the message and not in the list. A bank and an account number are shown only to the person who typed them.
- **On Home,** there is no page: the payment lands in the list, and the balance counts up.
- **On any other screen,** a small message comes down from the top: sign, name, `yazan@payzo`, amount. It stays 6 seconds. A tap opens the page, a swipe up closes it. It **waits while somebody types a PIN,** so it never lies over the name of the person they pay.

## 7. Movement

Only `transform`, `opacity` and `clip-path` move. With a six times slower processor, the sketch keeps 60 pictures a second (median 16.7 ms, longest 66 ms, at Start).

**Curves**

- Lively, 800 ms: `linear(0, 0.123, 0.386, 0.667, 0.895, 1.044, 1.116, 1.13, 1.108, 1.072, 1.036, 1.009, 0.992, 0.984, 0.983, 0.987, 0.992, 0.996, 0.999, 1.001, 1)`
- Soft, 500 ms: `linear(0, 0.066, 0.215, 0.392, 0.562, 0.708, 0.823, 0.908, 0.966, 1.001, 1.021, 1.029, 1.03, 1.027, 1.022, 1.017, 1.012, 1.008, 1.004, 1.002, 1)`
- Out: `cubic-bezier(.16, 1, .3, 1)`. Up: `cubic-bezier(.2, .6, .4, 1)`. Down: `cubic-bezier(.6, 0, .8, .4)`. Fall: `cubic-bezier(.5, 0, .9, .6)`.

| Moment | What happens | Times |
| --- | --- | --- |
| Content of a screen | Comes up 12 to 18 px and fades in | 480 ms, out, 30 to 60 ms after each other |
| Pressing | Shrinks to 96% | 140 to 160 ms |
| **First screen opens** | The night blue half and the ball come up, the letters stand up, the dot of the logo drops and bounces, the things fall into place | Half 620, ball 760 after 60, letters 800 after 260, dot 900 after 420, text from 300, things 960 each from 520, 80 apart |
| It rests | The things float: ±3.5% of their height, ±2.5° | 6.4 to 9.4 s, back and forth, only while they can be seen |
| **Start** | The things fly into the ball. The half and the ball shrink onto the bar and Scan, and the ball turns orange. The letters travel to their place on Home. The balance counts up | Things 300, 26 apart; shrinking 640 after 170, `cubic-bezier(.65, 0, .15, 1)`; ready after about 0.9 s |
| A way or a person is tapped | The card grows into the next panel (`clip-path`), and the person's name grows into the title | 420, out |
| Found | The name comes up from 86% | Soft |
| Refused | Shakes 8 px | 340 |
| A digit of the PIN | A ball drops into its place | 260 |
| Wrong PIN | The six balls jump out and fall. The message says how many tries are left | 760 |
| **Sent** | "نسأل البنك…": the balls jump one after the other. Then they jump to the panel's upper edge and become one ball: the money. Orange spreads from there, the ball sits down in its seat, turns night blue, and the check draws itself | Jump 440, 60 apart; orange 580; ball lively; check 360 after 260; title 600 after 200 |
| **Money arrives,** on Receive | The money ball falls on my code, light blue spreads, the panel comes up, and the ball sits down and gets its arrow. Six small balls jump out, and each one makes the number grow | Fall 560, spread 440, panel soft, balls 560 from 420, 80 apart; ready after about 1.3 s |
| Back to Home | The large amount becomes the small one in the list, the row lights up, and the balance counts | 560; balance 700 after 480; light 1500 |
| Small message | Comes down, the arrow drops into its tile | Soft; out 240 |
| Pull to refresh | The dot of the logo flies up and bounces back | 760 |
| On Home, and when somebody comes back to the app | The dot hops to the other letter and back, once. In the sketch it does so every 6 s (see "First screen" for why) | 1900, after 3600 |

- **The real answer decides, not the movement.** The balls jump for as long as the bank takes. "وصلت!" comes only after the server says that the money has arrived.
- **Nobody has to wait for a movement.** Everything can be tapped while it plays, and the next tap ends it.
- **Without motion** (`prefers-reduced-motion`), screens change with a short fade, and everything lies in its last place. All of it works. Extend `--quick` and `--smooth` to the new times, so that one setting switches everything off.
- Small vibrations only where the phone allows them (not on iPhones).

## 8. Logo, icons and pictures

**The logo is زو,** the last two letters of بايزو: two people, and the dot that goes from one to the other.

| File in `build/` | For |
| --- | --- |
| The drawing, now in `web/packages/ui/src/logo/drawing.ts` | `ink` is a list of paths and `dot` is separate, because the dot is orange. Don't join the paths: where they touch, a hole appears |
| The flat logo, now in `docs/brand` | Mark and name in both scripts, on light, on dark, in one colour, and the app icon. `pnpm brand` makes them from the drawing |
| `letters-{light,dark}`, `ball-{light,dark}`, now in `web/packages/ui/src/logo` | The 3D logo, 640 × 576, and its dot, 170 × 170, as AVIF and WebP. The dot is a picture of its own, because it moves. It lies at 54.3% from the left and 13.78% from the top, and is 21.1% wide |
| `object/letters.py`, `finish.py`, `letters.json` | How they were made (give `finish.py` that folder for the result): Blender 5.3.1 as a Python module (`pip install bpy`), no window needed |
| The things on the first screen, now in `web/apps/payzo/src/features/sign-in/first-screen/things` | `scatter.py`, `sprites.py`, `outlines.py` and `note.py` in `things` make them. All are our own drawings. The note and the coins are invented and carry only "ل.س" |

After changing the drawing, run `pnpm brand` in `web/`. The app icon stays orange, so that people find it among others.

**Icons:** `lucide-react`, stroke 2.2. Phone `Smartphone`, name `AtSign`, bank `Landmark`, shop `Store`, sent `ArrowUpRight`, received `ArrowDownLeft`, arrived `ArrowDown`, check `Check`, paste `ClipboardPaste`, Face ID `ScanFace`, Scan `ScanLine`, change `ChevronsUpDown`, share `Share`, copy `Copy`, me `User`. The arrows for sent and received turn around in Arabic, so add both to the list in `styles.css`. Check that every name exists in the version we use.

## 9. Sizes and what can load late

| Limit | Today's rule | With the new look |
| --- | --- | --- |
| Code and styles of the first screen | 170 kB | The sketch needs 7.4 kB of styles and 22 kB of code (gzip) for **all** its screens and words. The app needs less for the first one |
| Fonts of the first screen | 30 kB | 20.6 kB |
| Everything the phone keeps | 260 kB, and it's almost full | Fonts save 40 kB. The 3D logo needs 24.8 kB for both themes (light 13.9, dark 10.9) |

- **`.size-limit.json` and `globPatterns` in `vite/pwa.ts` don't count pictures today.** The logo's pictures are on Home, which has to work without a connection. So add them to both, by name.
- **The things of the first screen aren't kept.** A person without an account needs a connection anyway.
- **Order on the first screen:** text and button first (they need no picture), then the 3D logo of the current theme only, then the things. Until the 3D logo is there, show the flat one in the same place. Give every picture its width and height, so nothing jumps.
- Use `<picture>` with AVIF, and WebP for old phones. WebP is about twice as large, so don't keep it.
- Load on demand: Receive with the QR code, the camera, the movements of "sent" and "money arrives". The movements need no library: the Web Animations API is enough.
- Pictures have to come from our own address, because of the app's security policy.

## 10. What isn't drawn yet

These need the same look. Draw them with the rules of section 1, and show them to the owner before building:

- **Other endings of a payment:** refused, no answer yet ("we're checking"), returned, settled. They must never look like the orange page.
- **A short note on a payment** (story 38, ticket #34). A place for it: a quiet row below the amount.
- "You paid this person the same amount a moment ago. Pay again?"
- The daily limit for looking up new people, and the limits for amounts.
- No connection, no bank linked yet, no payments yet, nobody paid yet.
- Sign-up, code, age, choosing a PIN, the lock screen, Scan, Activity, Me, and the pages for adding the app to the phone. The app has some of these: give them the new colours and shapes first.
- Shops: a person sees a shop's name and sign.

## 11. A good order for the work

1. **Colours, letters, corners,** the logo and the icons, in `web/packages/ui` and the gallery. Every screen of today changes with it. Tests: contrast, fonts and sizes.
2. **The bar with its seat,** the first screen, and Home with rows and signs. Tests: 320 px, both languages, both themes, without motion.
3. **Send:** to whom, finding, amount, PIN, sent. It belongs to tickets #34 (phone) and #38 (name and bank account).
4. **Receive and money arrives,** with the message at the top (tickets #41 and #39).
5. The states of section 10, each with its ticket.

In the spec, change "Brand and design": it says "white space", "a new identity is being designed" and names IBM Plex Sans Arabic.

**Done means:** no text runs out at 320 px or at 200% text size, everything works with a keyboard and a screen reader, every state of section 6 has a story in the gallery, all limits are kept, and the pull request has pictures in light, dark, Arabic and English.
