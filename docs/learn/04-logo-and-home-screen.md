# 4. The logo and the home screen

Ticket [#28](https://github.com/SuperMo0/Payzo/issues/28)

## What it does

Payzo has a logo now: a rounded **p** with two arcs in it, like a signal that leaves your phone. You can put the app on your home screen, where it opens full screen like any other app. Chrome, on Android and on computers, asks you itself after a tap. An iPhone can't ask, so a short guide shows which buttons to press.

Without internet the app still opens and says that you are offline. When the connection is back, it carries on by itself. And when a new version is out, the app offers it and waits for your answer.

## Where things are

| Place | What is in it |
| --- | --- |
| `web/packages/ui/src/logo/drawing.ts` | The drawing of the logo. Every icon and picture is made from it, with `pnpm brand` in `web/`. |
| [`docs/brand`](../brand/README.md) | The brand guide: how to use the logo and the colours, and how not to. |
| `web/apps/payzo/src/features/install` | The offer to add the app, and the guide for iPhones. |
| `web/apps/payzo/src/service-worker` | What keeps the app's files on the phone. |
| `web/apps/payzo/src/shared/connection` | Finds out whether there is a connection. |
| `web/apps/payzo/src/shared/releases` | Finds out about new versions. |

## Ideas worth knowing

**An app that is a web page.** There is no app store here. A small file, the *manifest*, tells the phone the app's name, its icons and that it wants the whole screen. The phone does the rest.

**One drawing, many sizes.** A phone wants the icon in several sizes. Android also cuts it into a circle or another shape, so that one needs more orange around the p. Drawing each by hand would soon give us icons that don't match. So a program makes them all from one drawing, and a test makes them again and compares.

**A helper between the app and the internet.** A *service worker* is a small program that the browser runs beside the page. It sees every request the page makes, and it can answer with a file it kept. That is how the app opens without internet. It is powerful, so ours has one strict rule: it keeps the app's own files, which are the same for everybody, and nothing else. Your name or a payment never goes in there, because somebody else may use the phone after you.

**"Online" can be a lie.** A phone on Wi-Fi says that it is online, also when the Wi-Fi leads nowhere. So the app doesn't believe it. When a request fails, it asks our server for the smallest answer there is. No answer at all means offline. An answer that takes long only means slow, and that is something else: telling people with a slow connection that they have none would be wrong, and annoying.

**Never change the app under somebody's hands.** A new version could simply load itself, but then the amount you were typing would be gone. So the new version waits beside the old one until you say yes, or until you close the app. If you have the app open twice, the other one stays as it is and gets its own offer.

**A page and its files belong together.** The names of our files change with their content. During an update, a phone could get the old page with the new files, or the other way round, and show nothing at all. So the list of files also has a fingerprint of the page. If one piece doesn't fit, the phone throws the new version away, keeps the old one and tries again later.

**Every kilobyte costs somebody money.** On a slow or expensive connection, the first visit decides whether people stay. We made it a fifth smaller, to about 196 kB, mostly by using the small edition of one package and packing the files tighter. Now a check fails when it grows past a limit, and it names what grew. The service worker waits too: it only starts when your first screen is finished.

## How we know it works

- **Installing.** A test installs the app in a real browser, opens it from there and checks that it has the whole screen. No program can press the buttons of an iPhone, so somebody has to try that part by hand.
- **Offline.** The tests cut the connection in different ways: no signal, Wi-Fi that leads nowhere, a very slow connection, and a server that is down. Only the first two may say "offline".
- **Nothing personal is kept.** A test uses the app with a made-up name and phone number, then searches every place where the browser can store something.
- **New versions.** A stand-in for our server publishes a "next version" with new file names. The tests check that nothing changes until somebody asks, also with two tabs open, and that half a version is never used.

## Try it yourself

- Open the app at <http://localhost:8080>, stop everything with `docker compose stop`, and reload the page. What still works?
- Start it again and watch the message disappear. You don't have to touch anything.
- In `drawing.ts`, change one number and run `pnpm brand`. How many files changed?
- Change a word in the app and run `docker compose up --build --wait`. Reload the page. Why do you still see the old word, and what does the app offer you?
