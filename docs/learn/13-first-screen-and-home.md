# 13. The first screen, the bar and Home

Ticket [#85](https://github.com/SuperMo0/Payzo/issues/85)

## What it does

Somebody who opens Payzo for the first time sees the logo on a light ball, with a note and four coins around it, and one sentence that says what Payzo does. They press Start. The money flies into the ball, and the whole picture shrinks until it is a small bar at the bottom of the screen. They sign in. With the last digit of the PIN, the ball turns orange and becomes the Scan button, the other places appear beside it, and the logo goes up to its place on Home.

So the first screen was the bar all along, only five times as large.

Home shows what is in the bank, large, with Send and Receive below it. Somebody with several accounts sees the one where money arrives in large digits and the others as rows. Without a bank, Home says what the first step is.

## Where things are

| Place | What is in it |
| --- | --- |
| `web/apps/payzo/src/features/sign-in/first-screen` | The words of the first screen, the picture (`stage`), the money around it (`things`) and how all of it moves (`movement`). |
| `web/apps/payzo/src/routes/_visitor` | The addresses for people who aren't signed in. |
| `web/apps/payzo/src/features/home`, `banks`, `payments` | The three parts of Home. |
| `web/packages/ui/src/tab-bar.tsx`, `seat.svg` | The bar, and the shape of the round place in it. |
| `web/apps/payzo/src/shared/movement.ts` | How anything moves to its place, what ends it, and what screens tell each other about it. |

## Ideas worth knowing

**First the end, then the way.** How does a large ball become a small one? You could tell the browser: "every moment, make it a little smaller". Then it has to work out the whole page sixty times a second, and a cheap phone can't keep up. We do it the other way round. The ball is small at once, in its new place. Then we ask how large it was before and where, and let the browser *draw* it like that for a moment, and let go. The page is worked out only once. This trick is called FLIP: first, last, invert, play.

**A button is where it is drawn.** While a button is on its way, a finger finds it where it looks to be, and not where it will end. So somebody who knows the place taps too early and hits nothing. That's why the first touch ends every movement at once, before the browser looks what is under the finger. By then the button is there. The first key ends it too, or the first digits of a phone number would get lost. Our first test for this didn't notice the mistake, because it sent the tap straight to the button. Now it touches the glass, like a finger.

**Who presses with a keyboard must stay where they are.** The eye hides the balance. In our first version, React built that part of the page anew each time, with another eye that looked the same. With a finger you see no difference. But the keyboard's place was on the old eye, and it was gone. So the eye now stays, and only the number above it changes.

**React throws the old screen away.** When you go to another screen, React removes the old one, and then there is nothing left that could move. So the picture isn't part of either screen. It lies around both and stays when they change. But React has changed the page before we can ask where the ball was. Only one old kind of component, a class, gets a chance to look right before that. It's the only class in the app.

**A hole is harder than what is left.** The ball sits in a round place in the edge of the bar. The first idea is to draw the whole bar and cut a hole out of it. But the bar's edge often falls between two of the phone's pixels. Then the edge is a half-dark pixel, the hole takes away a half-dark pixel, and a quarter stays: a thin line across the hole. So we never draw anything there. We draw only what is left of the bar.

**What comes when.** The words come first, because they are what people came for. Then the logo, then the money. If a picture never comes, nobody misses it: the flat logo stands in its place, and nothing jumps. And whoever has an account never downloads the first screen at all.

**A sum that would be wrong.** With three accounts, you may miss a line that says how much you have in all. We leave it out on purpose. Each number comes from another bank, at another moment, and some banks show none. Added up, they would look exact and not be.

**A number that counts must not lie.** The balance on Home counts up when it comes. But what is really in the page is the right number, from the first moment, only invisible. What you see counting is a second one that lies on top. So a screen reader never says a wrong amount.

**"Now" is only true for a minute.** Below the balance it says "at your bank, now". After a minute the word "now" goes away, because you may have bought something since. Without internet the number goes away too.

**Movement needs an end.** Some people can't read while something moves beside the text. The rule for websites is: what moves by itself for longer than five seconds must have a button to stop it. Ours is over before that. And whoever has told their phone that they want less motion sees none at all.

## How smooth is it?

A cheap phone has a slow processor, so we made ours six times slower and measured the time between two pictures, three times each. Sixty pictures a second means 16.7 milliseconds for each.

| Moment | Half of all pictures came within | The longest gap |
| --- | --- | --- |
| The first screen opens | 16.7 ms | 33 to 100 ms |
| Start | 16.7 ms | 200 to 283 ms, before anything moves |
| Back to the first screen | 16.7 ms | 167 to 183 ms, before anything moves |
| The last digit of the PIN, until Home stands | 16.7 ms | 117 to 250 ms, when Home takes the place of the PIN |
| Home, while the balance counts up | 16.7 ms | 117 to 150 ms, when Home comes |

So there is one gap at each tap, and it comes before the movement: the phone builds the next screen in that time. From the tap on Start to the first new picture it takes 0.03 seconds on a fast processor and about 0.2 on the slow one. After that, a few pictures are late at most, and the rest arrive in time, because the movement itself doesn't need our code any more.

The measurement ran on a computer without a graphics chip, while other work was going on. A real phone has one, but nobody has measured this on a real cheap phone yet.

## How we know it works

- **Start works at once,** also while the coins are still falling or somebody has just gone back. A test touches the place where the button will be, at four moments.
- **Back and forth and back:** after going to the phone number and back several times, nothing of the old screens is left in the page.
- **Only cheap things move.** A test asks the browser what is moving and stops anything but position, size and transparency.
- **No line in the seat.** A test takes a picture of the gap beside Scan, on four kinds of screens, and counts its colours. There may be only one.
- **No word is covered,** also on a small phone with text twice as large. A test compares the place of every line with every box that comes after it.
- **The smallest phone:** two payments have to fit above Scan on a screen of 320 by 568.
- **A picture that comes late moves nothing,** and one that never comes is not missed.

## Try it yourself

- In Chrome's developer tools, open "Animations" and set the speed to 10%. Then press Start.
- Turn on "Emulate CSS prefers-reduced-motion". What still moves?
- In `stage.css`, change `--across` of a coin. In which direction does it go, also in Arabic?
- Choose a very slow connection and open the first screen. In which order do things come?
- In `movement.ts`, make `resize` take 6,000 instead of 640 milliseconds. Can you type your number while the ball is still on its way?
