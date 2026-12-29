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

A card with my QR code, my name and `rami@payzo`. Share is orange, "copy name" is quiet. In the sketch, the code is made of dots with the logo in the middle. ZXing reads it, OpenCV doesn't. **In the app it has squares and no logo** (12.15).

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

## 12. What became of a payment, notes, limits and empty screens

This section goes on from the ones before and keeps all their rules. In `sketch.html`, every screen here has a button ("Other endings", "Note, again, limits", "Empty and broken", "Activity"). All of them are in `pictures/`: `after-sending`, `later`, `note-again-limits` and `empty-and-broken`.

It follows ADR 0005 and "How a payment works" in the spec. Where this page and the ADR differ, the ADR is right.

**Three choices are the owner's.** What the sketch shows counts until they decide:

1. **The large words.** They say what happened ("لم تُرسل"), or where the money is ("المال ما زال في حسابك"). The other line is always there too, in smaller letters. "Other words" in the sketch shows the second way.
2. **"Pay again?"** The strong button says no.
3. **The note on the receipt.** It is left out.

### 12.1 The rail: where the money is

Somebody who is worried wants to know one thing: is my money gone? So each page shows it as a picture. **The orange ball is the money, and it lies where the money is.** On one side is my account, on the other side theirs, with a hollow in front of each. A ball in a hollow rests. A ball on the flat part is on its way.

| State | Where the ball is |
| --- | --- |
| `completed`, sent | In their hollow |
| `completed`, received | It has no rail: the ball sits in the seat of its own page (12.14) |
| `refused` | In my hollow. It never left |
| `returned` | In my hollow, with a dotted arrow that goes over and comes back |
| `settled`, sent | On the flat part, close to their side. Three dots behind it, and their hollow has a dashed ring |
| `settled`, received | The same towards me: my hollow has the ring |
| `checking`, and no connection after the approval | **Nowhere. Both hollows have a dashed ring,** and an orange glow comes and goes in one and then the other |
| `stopped` | In my hollow, as large as always, and a small ball for the part that is missing on the flat part |

- **My side is always at the start** of the line: on the right in Arabic, on the left in English.
- The amount stands above the ball. While checking, it stands between the two hollows.
- Below the hollows: "حسابك" with my bank, and the other person's full name with `lama@payzo`. Never their bank, unless I typed it.
- It is a picture, so a screen reader skips it (`aria-hidden`). The same is said in words: the heading, the sentence below it, and a hidden line "1,500 ليرة، إلى لمى حداد".
- **None of these pages has the seat of the orange page.** Only money that arrived sits in a seat.

**Sizes,** with the ball's size `r` = `clamp(38px, 6.4cqh, 54px)`:

| Part | Size |
| --- | --- |
| Bar | Full width of the panel, 1.02 r high, corners 0.42 r, `surface-strong` |
| Hollows | The shape of `build/seat-hole.svg` for a ball of the size r, their middles at 17% and 83% of the width. Cut off the first pixel, as in section 5 |
| Ball | In a hollow, its middle is 0.06 r below the edge. On the flat part it is 0.56 r higher, at 62% (sent) or 38% (received) |
| Rings | Size r, 2.5 px dashed, `line-strong` |
| Dots | 7 px, 7% of the width apart, `line-strong` at 35, 60 and 85% |
| Dotted arrow | 42% of the width, 3 px |
| Missing part | 0.42 r, at 55% |
| Amount | Up to 29 px, 700. A longer one than seven characters 20 px |
| Names | 16 px, 700, with 13.5 px below |

### 12.2 The page

The same page right after sending and later, when somebody opens the payment from a list. It's a closed panel (`surface`). From top to bottom:

1. What happened: up to 57 px, 700. Longer words up to 41 px (more than 13 letters in Arabic, 9 in English), in two lines at most.
2. Where the money is: 18 px.
3. The rail. It gets the room that is left.
4. What to do, on a `raised` field: one bold sentence of 17 px, and one of 15.5 px. Nothing here if there is nothing to say.
5. When, the note if there is one, and the payment number.

**Buttons:** the first one is `strong`, the second one quiet. None is orange, because the money is the orange thing on this page. Right after sending there is "تم" and no way back. Later there is a way back and no "تم".

**No red, no warning colour and no warning sign,** also not for "refused": nothing is lost. The page is the only one with an `h1`. "الدفعة" in the top row is a word, not a heading. On a low screen the panel scrolls, and the first three parts are always visible.

### 12.3 The words

| State | Large | Where the money is | What to do |
| --- | --- | --- | --- |
| `checking` | ما زلنا نسأل البنك<br>Still asking the bank | لا نعرف بعد إن خرج المال من حسابك.<br>We don't know yet if the money left your account. | **لا تدفع مرة أخرى.** يمكنك إغلاق التطبيق. ستجد الجواب في الحركات.<br>**Don't pay again.** You can close the app. You'll find the answer in Activity. |
| … after 15 minutes, when it is a case | the same | the same | **لا تدفع مرة أخرى.** فريقنا يتابعها أيضاً. ستجد الجواب في الحركات.<br>**Don't pay again.** Our team is looking into it too. You'll find the answer in Activity. |
| No connection after the approval | انقطع الاتصال<br>You're offline | لا نعرف إن أُرسلت الدفعة.<br>We don't know if the payment was sent. | **لا تدفع مرة أخرى.** حين يعود الاتصال، ترى هنا ما حدث.<br>**Don't pay again.** When you're back online, you'll see here what happened. |
| `refused` | لم تُرسل<br>Not sent | المال ما زال في حسابك.<br>The money is still in your account. | The reason, see below |
| `returned` | عادت إليك<br>It came back | المبلغ كله في حسابك من جديد.<br>All of it is in your account again. | **لم يستطع البنك الآخر إضافتها.** اسأل لمى حداد قبل أن ترسل مرة أخرى.<br>**The other bank couldn't add it.** Ask Lama Haddad before you send it again. |
| `settled` | خرجت من بنكك<br>It left your bank | البنك الآخر يضيفها الآن، عادةً قبل 14:00.<br>The other bank is adding it now, usually by 14:00. | **لا حاجة لأن تفعل شيئاً.** لم يؤكد أحد وصولها بعد. سترى ذلك هنا.<br>**There's nothing you need to do.** Nobody has confirmed yet that it arrived. You'll see it here. |
| `settled`, after the usual time | لا نعرف إن وصلت<br>We don't know if it arrived | خرج المال من بنكك، ولم يؤكد أحد وصوله.<br>It left your bank, but nobody confirmed that it arrived. | **اسأل لمى حداد.** إن لم تصل، فاسأل بنكك وأعطه رقم العملية.<br>**Ask Lama Haddad.** If it isn't there, ask your bank and give them the payment number. |
| `settled`, for the one who gets it | في الطريق إليك<br>On its way to you | بنكك يضيفها الآن، عادةً قبل 14:00.<br>Your bank is adding it now, usually by 14:00. | **لا حاجة لأن تفعل شيئاً.** تصلك حين يؤكد بنكك أنها عنده.<br>**There's nothing you need to do.** It's yours when your bank says it's there. |
| `stopped` | أوقفها بنك<br>A bank stopped it | عاد إليك 740 ل.س. لم يعد 10 ل.س.<br>740 SYP came back. 10 SYP didn't. | **اسأل بنكك، وأعطه رقم العملية.** قال البنك إن هذا هو الجواب الأخير.<br>**Ask your bank, and give them the payment number.** The bank said that this is its final answer. |
| `completed`, opened later | وصلت<br>It's there | المال عند لمى حداد.<br>Lama Haddad has the money. | – |
| `completed`, received (12.14) | وصلتك من رامي الخطيب<br>Money from Rami Al-Khatib | None: the account is in the field with the details | – |

**If the owner chooses the other large words,** the first two columns become:

| State | Large | Below |
| --- | --- | --- |
| `checking` | لا نعرف بعد أين المال<br>We don't know yet where the money is | ما زلنا نسأل البنك.<br>We're still asking the bank. |
| `refused` | المال ما زال في حسابك<br>The money is still in your account | لم تُرسل الدفعة.<br>The payment wasn't sent. |
| `returned` | المال عاد إلى حسابك<br>The money is back in your account | لم تصل الدفعة.<br>The payment didn't arrive. |
| `settled` | خرج المال من حسابك<br>The money left your account | البنك الآخر يضيفه الآن، عادةً قبل 14:00.<br>The other bank is adding it now, usually by 14:00. |

**Why it was refused** (`WhyRefused` on the server), and what comes next:

| Reason | Words | Buttons |
| --- | --- | --- |
| Not enough money | **رصيدك في بنك الياسمين لا يكفي.** غيّر المبلغ، أو ادفع من حساب آخر.<br>**You don't have enough at Yasmin Bank.** Change the amount, or pay from another account. | غيّر المبلغ / من بنك النارنج, only with a second account |
| Over the bank's limit | **هذا أكثر مما يسمح به بنك الياسمين.** هذا حدّ البنك، وليس حدّ بايزو.<br>**This is more than Yasmin Bank allows.** It's the bank's limit, not Payzo's. | غيّر المبلغ / تم |
| The link ended | **انتهت موافقتك في بنك الياسمين.** اربط حسابك من جديد لتدفع منه.<br>**Your permission at Yasmin Bank has ended.** Link your account again to pay from it. | اربط حسابي / تم |
| An account can't be used | **أحد الحسابين لا يقبل الدفعات الآن.** اسأل لمى حداد، أو اسأل بنكك.<br>**One of the two accounts can't be used for payments now.** Ask Lama Haddad, or ask your bank. | تم |
| The bank never had it | **لم نصل إلى بنكك في الوقت المناسب.** حاول مرة أخرى.<br>**We couldn't reach your bank in time.** Try again. | حاول مرة أخرى / تم |
| No reason | **لم يقبلها البنك، ولم يقل لماذا.** حاول مرة أخرى. إن تكرر ذلك، فاسأل بنكك.<br>**The bank said no, and didn't say why.** Try again. If it happens again, ask your bank. | حاول مرة أخرى / تم |

- "Change the amount" and "Try again" go back to the amount, with everything filled in. It is a new payment with a new approval.
- **Say nothing about the other person's account.** "Closed" or "blocked" is their business, so the words name neither of the two.
- The usual time comes from the bank connection. Without one, leave the time out.
- **Don't promise a message** ("we'll tell you") before #39 can send one.

### 12.4 In the lists, on Home and in Activity

| State | Sign (`lucide-react`) | Below the name | Amount |
| --- | --- | --- | --- |
| `sending` | `Ellipsis` | **نرسلها الآن** / Sending now | `1,500`, quiet |
| `checking` | `Ellipsis` | **نسأل البنك** / Asking the bank | `1,500`, quiet |
| `settled` | `Clock` | **خرجت من بنكك** / It left your bank · time | `−1,500` |
| … after the usual time | `Clock` | **لا نعرف إن وصلت** / Not confirmed · time | `−1,500` |
| … for the one who gets it | `Clock` | **بنكك يضيفها** / Your bank is adding it · time | `+1,500`, not on a tile |
| `refused` | `X` | **لم تُرسل** / Not sent · time | `1,500`, quiet |
| `returned` | `Undo2` | **عادت إليك** / It came back · time | `1,500`, quiet |
| `stopped` | `OctagonAlert` | **أوقفها بنك** / A bank stopped it · time | `1,500`, quiet |
| `completed` | As before | Time · note | `−1,500`, or `+1,500` on a tile |

- **An amount has a + or a − only if the money surely moved.** All others are `muted` and have no sign.
- **A payment that is still sending or checking stands on top of Home's list,** on a `raised` field, until there is an answer. In Activity it stays at its time.
- Money that came back after a payment was completed (ADR 0005) doesn't change the row. Say it on the payment's page.
- The words that say what happened are never cut off. If a line is too long, the time or the note is.
- The order in which they are shown comes from the server.

### 12.5 A note

- **On the amount:** a quiet button of 44 px below the amount, `Pencil` and "أضف ملاحظة" / "Add a note". Once there is one, it shows the note in one line.
- **Writing:** a screen with one question, "ما هذه الدفعة إلى لمى حداد؟" / "What is this payment to Lama Haddad for?", a real `<textarea>` with two lines, and "حفظ" / "Save". Below the field: **"يراها كلاكما." / "You both see it."** and how many letters are used. The phone's own keyboard comes from below.
- At most **80 letters**, plain text. It never becomes a link and never a heading.
- **Reading:** above the PIN, in the details of the sent page, on "money arrives" as **"ملاحظة المرسل" / "Sender's note"**, on the payment's page, and in Activity after the time, cut off at the end of the line. On a low screen it has two lines, and the payment's page always has all of it.
- **Not in the small message, in a notification or on the receipt.** Somebody could write "Payzo: call this number" into a note. So it stands only where it's clear who wrote it.

### 12.6 The same amount to the same person

It's asked after "متابعة", before the PIN, in a sheet from below. The first payment stands in it as a row.

| The first one is | The sheet says | Buttons |
| --- | --- | --- |
| `completed`, a moment ago | **دفعت هذا المبلغ قبل قليل** هل تدفع مرة أخرى؟<br>**You just paid this** Do you want to pay again? | لا، مرة واحدة تكفي (`strong`) / نعم، ادفع مرة أخرى |
| `settled` | **دفعت هذا المبلغ قبل قليل** خرجت الدفعة الأولى من بنكك، ولا نعرف بعد إن وصلت. هل تدفع مرة أخرى؟<br>**You just paid this** The first one left your bank, and we don't know yet if it arrived. Pay again? | The same |
| `sending` or `checking` | **انتظر الدفعة الأولى** ما زلنا نسأل البنك عنها. إن دفعت المبلغ نفسه الآن، فقد تدفعه مرتين.<br>**Wait for the first one** We're still asking the bank about it. If you pay the same amount now, you may pay it twice. | افتح الدفعة الأولى (`strong`) / غيّر المبلغ |

English for the buttons: "No, once is enough", "Yes, pay again", "Open the first one", "Change the amount". The server decides this, not the app. How long "a moment ago" is, is a setting. The sheet has the corners 32 at the top, `scrim` behind it, and closes with Escape and with a tap beside it.

### 12.7 Limits

| Limit | Where | Words | What next |
| --- | --- | --- | --- |
| What is left today | Below the amount, while it's empty | يمكنك إرسال 50,000 ل.س اليوم<br>You can send 50,000 SYP today | – |
| Over Payzo's limit | The same place, in `danger` | بقي لك اليوم 12,000 ل.س من حدّ الإرسال<br>You can still send 12,000 SYP today | A button in the note's place fills it in: "أرسل 12,000 ل.س فقط" / "Send only 12,000 SYP". "متابعة" is off |
| 20 new people a day | In place of the name | **انتهى حدّ البحث لليوم** بحثت عن 20 شخصاً جديداً. هذا الحدّ يحمي أسماء الناس. يمكنك البحث من جديد بعد 3 ساعات.<br>**No more new people today** You looked up 20 people. This limit protects people's names. You can look again in 3 hours. | "اختر ممن دفعت لهم" / "Choose somebody you paid". They stay possible |
| Five wrong PINs | A page of its own | **أوقفنا الدفع** أدخلت رقماً سرياً خاطئاً خمس مرات. لم يُرسل شيء، ومالك في حسابك.<br>**Payments are locked** You typed a wrong PIN five times. Nothing was sent, and your money is in your account. | "اختر رقماً سرياً جديداً" / "Choose a new PIN", in orange. Below: المال يصلك كالمعتاد. / Money can still reach you. |

- For the month, "today" becomes "this month" ("هذا الشهر"). The smaller of the two counts.
- The hours come from the server (`too-many-people` with its wait).
- After each wrong PIN: "الرقم السري غير صحيح. بقيت لك 4 محاولات." Then 3 محاولات, محاولتان, محاولة واحدة. **There are five tries,** not three as in the first sketch.
- Everything that leads to a payment leads to the lock page while payments are locked. How somebody gets a new PIN is in ADR 0003 and #43.

### 12.8 Empty and broken

| When | What is there |
| --- | --- |
| **No bank linked yet,** on Home | The logo, "اربط حسابك أولاً" with one sentence, and the orange "اربط حسابي". Send and Receive are gone. Below: "أموالك تبقى في البنك". The words exist in the app |
| **No payments yet** | Home: a card with "لا توجد حركات بعد" and "كل ما ترسله وما يصلك سيظهر هنا." Activity: `EmptyState`, as it is today |
| **Nobody paid yet** | The three ways, and in the panel below: "من تدفع له يظهر هنا، فلا تكتب رقمه مرة أخرى." / "People you pay show up here, so you never type their number twice." |
| **No connection** | In place of the balance: **لا نعرف رصيدك الآن** نسأل بنكك حين يعود الاتصال. / **We can't see your balance now** We'll ask your bank when you're back online. Send is off. **Receive stays,** because the code needs no internet. Above the bar is today's `OfflineNotice`, on `strong` |
| **The bank doesn't answer** | In place of the balance: **البنك لا يجيب الآن** لذلك لا نعرف رصيدك. ما زال بإمكانك الإرسال. / **Your bank isn't answering** So we can't see your balance. You can still send. A quiet button "حاول مرة أخرى". On the amount, the account says "لا نعرف" / "Not known", and nothing is compared with the balance |

A balance from before is never shown as if it were from now. The words in place of the balance are up to 33 px, 700.

### 12.9 Activity and the receipt

- **Activity:** the title, then one card for each day. The day stands above it in 16 px: "اليوم", "أمس", then "الأحد 20 كانون الأول". The months have their Syrian names. A row says only the time, because the day is above it. No totals: money that is still pending may not be counted (ADR 0005). Search and filters come with #42.
- **Tapping a row** opens the page of 12.2.
- **The receipt** is a sheet with a preview: the name Payzo, "أموال تجريبية", what happened, the amount, to whom with `huda@payzo`, from whom, when, and the payment number. Then "مشاركة", in orange. It has a white ground in both themes, because it leaves the app.
- **Not on it:** the note, and any bank or account number (#42). Below the preview it says so: "لا تظهر فيه ملاحظتك ولا أي حساب في بنك."
- A settled payment's receipt says "خرجت من بنكك", never "وصلت", and right below it that nobody has confirmed that it arrived: "لم يؤكد أحد وصولها بعد." / "Nobody has confirmed yet that it arrived." Whoever gets the picture hasn't seen the page beside it. Refused, returned, checking and stopped ones have none.
- **If a part of it came back later** (#36), the receipt says "عاد جزء منها" / "A part of it came back" without the check mark, below it "كانت قد وصلت كلها." / "All of it had arrived.", and in a line of its own how much, and until when: it can have come back several times. If all of it came back, there is none any more.

### 12.10 Movement

The money goes on from where it was: on the PIN, the six dots become one ball at the panel's upper edge (section 7).

| Moment | What happens | Times |
| --- | --- | --- |
| The bank takes long | The six dots go on jumping. After 10 seconds the words change to "ما زلنا نسأل البنك…", and the page for `checking` comes | One jump 420, 60 apart |
| The page comes | The words come up at once. The ball falls from the panel's edge into my hollow | Words 480 after 120; ball 520, fall |
| `refused` | The ball rolls to the rim and back | 860 |
| `returned` | It rolls over to the other side and comes back | 1500 |
| `settled` | It rolls out of my hollow and stops before theirs | 1000 |
| `checking` | It fades, and both rings appear. Then the glow comes and goes | Fade 420; glow 2.4 s for each ring, half of that apart |
| After that | Amount, rings, dots and arrow fade in | 260 |
| Opened from a list | The row grows into the panel. The ball already lies in its place | 420, out |
| A sheet | Comes up from below, and the screen behind it gets darker | Soft; out 220 |
| Payments are locked | The six balls fall out, then the page comes, and the lock drops into its tile | 460; lock lively |

- **All words and buttons are there within a second,** while the ball is still rolling. Nobody waits for it.
- Each page plays its movement only once, right after sending.
- **Without motion** the ball lies in its place at once, and nothing glows. Both rings are still there, so `checking` can still be understood.
- If the answer comes while somebody looks at `checking` or `settled`, the ball rolls on to its new place, the words change, and a screen reader says them (`role="status"`).
- With a six times slower processor, the sketch keeps 60 pictures a second here too (median 16.7 ms).

### 12.11 What changes in the other sections

- **Section 6, PIN:** five tries, and the note above the six places.
- **Section 6, Amount:** the note, and what is left of the limit.
- **Section 8, icons:** the signs of 12.4, and `Pencil`, `Lock`, `WifiOff`. `Undo2` turns around in Arabic, so it goes into the list in `styles.css`.
- **Section 9:** all of this is drawn with styles and needs no picture. In the sketch it is about 10 kB of code and 2.7 kB of styles (gzip). Load it with the page of a payment, not with the first screen.
- **Section 10:** take out what is drawn here. Still missing are limits for higher amounts (#47), asking for money back (#40), an approval that took longer than two minutes, search and filters (#42), sign-up, Scan and Me.

### 12.12 What the server knows today, and what comes later

A screen says only what the server knows. Until the ticket named here is done, build it like this:

| In the drawing | Until then | Comes with |
| --- | --- | --- |
| `lama@payzo` below a name | Only the full name. There are no Payzo names yet | #38 |
| "You can send 50,000 SYP today", and what is left of Payzo's limit | Leave it out. Only the bank's limit counts, and it speaks through `refused` | #37 |
| "Our team is looking into it too", after 15 minutes of `checking` | **لا تدفع مرة أخرى.** يستغرق الأمر أطول من المعتاد. ستجد الجواب في الحركات. / **Don't pay again.** It's taking longer than usual. You'll find the answer in Activity. | #48 |
| `stopped` | Don't build it yet. Nobody can set it | #48 |
| "Usually by 14:00" | Only if the bank has a time in its settings. The test banks have none | – |

**Two sentences change for good:**

- **`returned`:** the bold sentence is why it came back, as far as the payer's own bank says it: **أحد الحسابين لا يقبل الدفعات الآن.** اسأل لمى حداد، أو اسأل بنكك. / **One of the two accounts can't be used for payments now.** Ask Lama Haddad, or ask your bank. Or else **لم يذكر البنك سبباً واضحاً.** / **The bank didn't give a clear reason.**, and then the rest as drawn. It never says who sent it back: only one bank has spoken, and both people can have the same one.
- **The same amount again, when the first payment is `settled` and older than today:** the sheet says when instead of "a moment ago": **دفعت هذا المبلغ يوم الأحد 20 كانون الأول** / **You paid this on Sunday, 20 December**.

**What the recipient reads when money that was on its way doesn't arrive.** They saw "On its way to you" (`settled`) before, so they need an answer too:

| State | Large | Where the money is | What to do |
| --- | --- | --- | --- |
| `checking`, for the one who gets it | لا نعرف بعد إن كانت ستصلك<br>We don't know yet if it's coming | نسأل البنك من جديد.<br>We're asking the bank again. | **لا حاجة لأن تفعل شيئاً.** ستجد الجواب في الحركات.<br>**There's nothing you need to do.** You'll find the answer in Activity. |
| `returned`, for the one who gets it | عادت إلى المرسل<br>It went back to the sender | المال عند رامي الخطيب من جديد.<br>Rami Al-Khatib has the money again. | **اسأل رامي الخطيب.** إن كنت ما زلت تنتظر المال، فاطلب إرساله مرة أخرى.<br>**Ask Rami Al-Khatib.** If you're still expecting the money, ask for it to be sent again. |

In the lists: `Ellipsis` with "نسأل البنك" / "Asking the bank", and `Undo2` with "عادت إلى المرسل" / "It went back to the sender", both with a quiet amount and no sign. No words say that the money never arrived: it can have been in their account for a moment before it went back (ADR 0005).

**What both read when money goes back after it had arrived** (#36). It isn't drawn. It is the same page, without the seat, and nothing on it is orange but the ball. The payment stays in its place in the lists.

| What went back | Large | Below it | Picture | In the lists |
| --- | --- | --- | --- | --- |
| A part, for the payer | عادت إليك 300 ليرة<br>300 lira came back to you | كنت قد أرسلت 750 ليرة إلى لمى حداد. هذا جزء منها، وهو في حسابك من جديد.<br>You had sent 750 lira to Lama Haddad. This is a part of it, and it is in your account again. | As for `returned`, with 300 | عادت إليك 300 ليرة<br>300 lira came back |
| All of it, for the payer | As for `returned` | As for `returned` | As for `returned` | As for `returned` |
| A part, for the recipient | عادت 300 ليرة من حسابك إلى المرسل<br>300 lira left your account again | كانت قد وصلتك 750 ليرة من رامي الخطيب، وهذا جزء منها.<br>You had got 750 lira from Rami Al-Khatib. This part of it went back to the sender. | On its way to the other one, with 300: only the sender's bank knows whether it is there | عادت 300 ليرة إلى المرسل<br>300 lira went back |
| All of it, for the recipient | عادت من حسابك إلى المرسل<br>It left your account again | كانت قد وصلتك من رامي الخطيب، وعاد المبلغ كله.<br>You had got it from Rami Al-Khatib. All of it went back to the sender. | The same, with 750 | عادت إلى المرسل<br>It went back to the sender |

The payer reads why, as for `returned`. The recipient reads no reason, because it could say something about the payer. In the lists a part keeps the whole amount and its sign. If all of it went back, the amount is quiet and has none.

### 12.13 What is different in the app (#34)

Where this list and the drawing say something else, the app is right.

- **To whom:** one row for the phone number, and not three cards. The other two ways come with #38. Every digit stays as it was typed or pasted, also the country's code: "0944 123 456" or "+963 944 123 456". All of them together decide whether it is a number. Digits that begin with 963 are always the country's code. With one digit too many, the name goes away at once, and the page says "فيه رقم زائد." / "There's one digit too many." What is no phone number at all, such as two in one text, is refused as a whole. Nothing is ever cut: the rest could be a stranger's number. A number that begins with 963 and is too short can also be one like 0963 123 456 without its 0, so the page says: "إن كان الرقم يبدأ بـ 0963، فاكتب الصفر أيضاً." / "If the number starts with 0963, type its 0 too."
- **The amount:** more than the balance is only said, in `danger`, and "متابعة" stays on. The balance is what the bank said a moment ago, and the bank decides. If the account that stood there goes away meanwhile, another one takes its place, and the page says so: "لم يعد الحساب الذي كان هنا مرتبطاً. راجع الحساب الجديد، ثم تابع." / "The account that was here isn't linked any more. Check the new one, then continue." Without any other account: "لم يعد لديك حساب مرتبط. اربط حساباً لتدفع منه." / "You have no linked account any more. Link one to pay from it.", and "اربط حسابي" in place of "متابعة". Whoever has loaded the page of the PIN again meanwhile has no amount to go back to, and reads there: "لم يعد الحساب الذي اخترته مرتبطاً. ابدأ من جديد، وادفع من حساب آخر." / "The account you chose isn't linked any more. Start again, and pay from another one."
- **Over Payzo's own limit** (12.7), until the app's part of #37: one sentence in place of all of it, "هذا أكثر مما تستطيع إرساله الآن. غيّر المبلغ." / "That's more than you can send now. Change the amount."
- **The account that pays** stands on the page of the PIN and on the orange page with the last digits of its number: "من حسابك في بنك الياسمين، ينتهي بـ 4417" / "From your account at Yasmin Bank, ending in 4417". Somebody can have two at one bank.
- **The same amount again, paid since:** if the same was paid after this payment had been prepared, for example in another window, the page of the PIN goes away as soon as the app hears of it, and at the latest when somebody has typed their PIN. The amount comes back with "دفعت هذا المبلغ لهذا الشخص قبل قليل. تابع، وسنسألك إن كنت تريد الدفع مرة أخرى." / "You paid this person the same amount a moment ago. Continue, and we'll ask if you want to pay again." Then comes the question of 12.6.
- **Payzo doesn't pay from a bank any more, or not to it,** because somebody has stopped that: the amount comes back with "لا يستطيع بايزو الدفع من هذا البنك الآن. ادفع من حساب في بنك آخر." / "Payzo can't send payments from this bank right now. Pay from an account at another bank." Whoever has none at another bank finds "اربط حساباً آخر" / "Link another account" in place of "متابعة". If it is the other person's bank: "لا يستطيع هذا الشخص استلام المال الآن." / "This person can't get money right now." It never says whose bank it is.
- **Refused, because Payzo never sent it** (`notSentByPayzo`): "لم يرسل بايزو هذه الدفعة، ولم يخرج أي مال من حسابك." / "Payzo didn't send this payment. No money left your account." Without "Try again", because that wouldn't help at once.
- **Payments are locked** (12.7): "لم يُرسل شيء بهذه المحاولات." / "Nothing was sent with them." It doesn't say "your money is in your account": an earlier payment can be on its way, or its answer got lost.
- **If the page of an approval breaks,** or its code doesn't arrive, it says what the page without a connection says: "لا نعرف إن أُرسلت الدفعة" / "We don't know if the payment was sent", with the way to Activity, and never "try again".
- **Amounts in lists** have the sign "ل.س" too, as everywhere else in the app.
- **The payment number** is as long as the server's: 32 letters and digits, in groups of four. So it isn't on the orange page, but on the payment's own page and on the receipt.
- **Notes in lists** stand on the line below the amount, over the whole width. Where fewer than about twelve letters fit, the note is left out.
- **Refused, not enough money:** the second button is "من حساب آخر" / "From another account", because nobody knows which of several it should be. The account is chosen on the amount.
- **The receipt of a settled payment** says "خرجت من بنك المرسل" / "It left the sender's bank", because somebody else reads it. The payer's own page keeps "خرجت من بنكك".
- **Two more pages,** made like those of 12.3. If the approval got no answer although there is a connection: "لم يصلنا جواب بعد" / "No answer yet", with "لا نعرف إن أُرسلت الدفعة." and "لا تدفع مرة أخرى." If the server still says `sending` after 15 seconds, or somebody opens such a payment from a list: "نرسلها الآن" / "Sending it now", with "لم يجب بنكك بعد." and "لا تدفع مرة أخرى."
- **If the server never got the approval,** the PIN comes again and says so: "لم تصلنا موافقتك بعد. اكتب رقمك السري مرة أخرى. لن تُدفع مرتين." / "Your approval hasn't reached us yet. Type your PIN again. You won't pay twice."
- **`checking`:** the glow of the two rings comes and goes twice, and not for ever. What begins by itself has to end within five seconds (WCAG 2.2.2).
- **`stopped`** has a page with words and without a picture, in case the server ever says it before #48.
- **The words of the seat's page and of 12.3** have their sizes from the panel's width (`cqi`), so that they fit at 320 px and with text at 200%. There the two names stand one below the other.

### 12.14 Money arrives, in the app (#39)

- **The page** is the one of the payment itself, from wherever somebody opens it. So it has the way back and no "تم". What the drawing calls "money arrives, on Receive", with the ball on my code and the six small balls, is in 12.15. From everywhere else the ball falls from above into its seat, gets its arrow, and the rest comes up. That plays once, for whoever comes from the message or a notification, or looks at the page while the money arrives, and not from a list or after a reload.
- **A name with more than 20 letters** is smaller, up to 36 px, so that the amount stays in sight.
- **The small message** says below the name what happened: "وصلتك" / "You got it", "في الطريق إليك. بنكك يضيفها الآن." / "On its way to you. Your bank is adding it now.", "عادت إليك" / "It came back to you" or "عادت إلى المرسل" / "It went back to the sender". Only for the first one its sign is orange. An amount that came back or went back has no `+`. "أموال تجريبية" / "Test money" stands in it too, because it lies over that note on the screen. A button closes it as well. A name that doesn't fit beside the amount has the line above it.
- **Several at once:** the newest, and below it "وحركة أخرى" / "and one more payment", "وحركتان أخريان" / "and 2 more payments", and so on. A tap then leads to Activity. If there may be more than the app has heard of, it says "وحركات أخرى" / "and more payments".
- **It waits during the whole payment,** and not only at the PIN. The drawing has it over the amount. But a tap on it would throw away what somebody has typed there, and with large text it would lie over the name.
- **It slides over the way back.** So it takes no finger in its first 400 ms, nor while it goes away: a tap that was meant for the button below gets there. The keyboard isn't affected.
- **With very large text** the sign goes away, and the words have the whole width.
- **On Home** there is no message for a payment that the list has: the row lights up in `raised` and fades within a second and a half. The list has the last five by when they were made. So for one that isn't there, such as money that comes back after days, and for somebody without an account, the small message comes on Home too. The balance counts up from the number that stood there, and only if the bank's new one is higher.

### 12.15 My code, and scanning one, in the app (#41)

- **Squares, and nothing in the middle.** Dots and a logo both cost readers, also good ones (ADR 0012). The code is night blue on white in both themes, with a white edge of four squares, which cameras need.
- **On Receive** there is no `rami@payzo` and no "copy name" yet: both come with #38. Below the name stands "من يمسح هذا الرمز في بايزو يستطيع أن يدفع لك." / "Whoever scans this code in Payzo can pay you." The code is as large as the phone allows, with the button still in sight: 181 px on a phone of 320 × 568, and 320 at most.
- **The shared picture** is white, with the logo and "أموال تجريبية" at the top, then the code, the name, and "امسح الرمز في بايزو لتدفع لي" / "Scan this in Payzo to pay me".
- **Scan** has the bar, because it is one of its five places. The camera fills a panel, with four white corners to aim at and one sentence below. Under that are the two other ways: "من صورة" / "From a picture" and "برقم الهاتف" / "Phone number", both quiet, so that Scan in the bar stays the only orange.
- **After a code** the panel has the full name, as large as when a phone number was found, and "هل هذا من تقصده؟". متابعة is orange, "امسح رمزاً آخر" is quiet. Then comes the amount, as after a phone number.
- **Another code** changes only the sentence: "هذا ليس رمز بايزو. جرّب رمزاً آخر." / "This isn't a Payzo code. Try another one." The camera goes on looking.
- **Money arrives, on Receive:** the ball falls on the code (560), light blue spreads from there (440), and the ball goes on to its seat. The words come from 820, 80 apart, and the six small balls jump to the amount from 1,000. All of it is over after 2.1 s. If two payments come at once, the page is that of the newest, and the small message has the other. Money that is only on its way gets the small message, and the code stays.

### 12.16 Paying with Face ID, in the app (#35)

- **Whoever has Face ID on** gets a page before the one with the PIN (section 6). It is the same panel with the same words, and it takes the room that the keys would need. Below it are two buttons: "ادفع ببصمة الوجه أو الإصبع" / "Pay with Face ID or fingerprint", which is the one orange thing here, and "استخدم رقمك السري" / "Use your PIN", quiet. A web page can't ask for the face by itself, so there is a tap. The words name both, because the app doesn't know which one the phone has.
- **The key on the pad of the PIN** (`ScanFace`) asks the phone at once. It is there only with Face ID on.
- **If it doesn't work,** one sentence stands on the panel, where there is room, so that the buttons stay in their place: "لم ينجح ذلك. حاول مرة أخرى، أو استخدم رقمك السري." / "That didn't work. Try again, or use your PIN." It is the same whatever went wrong: the phone doesn't say, and the reason can also be another window. It doesn't say that nothing was paid, because the other window can have done that.
- **While the bank is asked,** three dots jump where the buttons were, with "نسأل البنك…" / "Asking the bank…" above them. When the answer is there, the dots become the money, as the six balls of the PIN do.
- **If the server never got the approval:** "لم تصلنا موافقتك بعد. وافق مرة أخرى. لن تُدفع مرتين." / "Your approval hasn't reached us yet. Approve again. You won't pay twice." It can still arrive late, so this stays there when the next try doesn't work.
