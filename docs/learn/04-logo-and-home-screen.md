# 4. The logo and the home screen

Ticket [#28](https://github.com/SuperMo0/Payzo/issues/28)

*The colours, letters and the logo have changed since then: see [10. The new look](10-the-new-look.md). The ideas are the same.*

## What it does

Payzo has a logo now: a rounded **p** with two arcs in it, like a signal that leaves your phone. You can put the app on your home screen, where it opens full screen like any other app. Chrome, on Android and on computers, asks you itself after a tap. An iPhone can't ask, so a short guide shows which buttons to press. A page in Safari can't find out either whether you have added the app, so there "Me" goes on offering it.

Without internet the app still opens and says that you are offline. When the connection is back, the screen updates by itself. Payments are different: what you tap without internet fails at once and is never sent later. And when a new version comes out while the app is open, the app offers it and waits for your answer.

## Where things are

| Place | What is in it |
| --- | --- |
| `web/packages/ui/src/logo/drawing.ts` | The drawing of the logo. Every icon and picture is made from it, with `pnpm brand` in `web/`. |
| [`docs/brand`](../brand/README.md) | The brand guide: how to use the logo and the colours, and how not to. |
| `web/apps/payzo/src/features/install` | The offer to add the app, and the guide for iPhones. |
| `web/apps/payzo/vite/pwa.ts` | The app's name and icons for the phone, and the list of files that the phone keeps. |
| `web/apps/payzo/src/service-worker` | How the phone uses the files it kept. |
| `web/apps/payzo/src/shared/connection` | Finds out whether there is a connection. |
| `web/apps/payzo/src/shared/releases` | Finds out about new versions. |

## Ideas worth knowing

**An app that is a web page.** There is no app store here. A small file, the *manifest*, tells the phone the app's name, its icons and that it wants the whole screen. The phone does the rest.

**One drawing, many sizes.** A phone wants the icon in several sizes. Android also cuts it into a circle or another shape, so that one needs more orange around the p. Drawing each by hand would soon give us icons that don't match. So a program makes them all from one drawing, and a test makes them again and compares.

**A helper between the app and the internet.** A *service worker* is a small program that the browser runs beside the page. It sees every request the page makes, and it can answer with a file it kept. That is how the app opens without internet. It is powerful, so ours has one strict rule: it keeps the app's own files, which are the same for everybody, and nothing else. Your name or a payment never goes in there, because somebody else may use the phone after you.

**Don't build what already exists.** Our first service worker was written by hand, and it worked. Then we replaced it with *Workbox*, which very many websites use. It makes the list of files, keeps them, asks the server first with a time limit, and clears away what is old. Others have already found its mistakes, and somebody goes on repairing it. We did the same with the check for the size of the app, the compressed files and several small helpers. Each time the question was: what do most people use, and is there something it can't do for us? Only that part is still ours. For example, Workbox throws the files of the old version away as soon as a new one arrives, but a second tab may still need them. So twenty lines of ours keep them until that tab is closed. The tests of what you see on the screen stayed the same during all this, so they could tell us whether the new helper does everything the old one did.

**Ask first, then use what you have.** The helper could always answer with the page it kept. That is the fastest, but think of a new version with a mistake that leaves the screen empty: every reload would bring the same empty page back. So it asks our server for the page first. If no answer comes within two seconds, it opens the kept one. Now one reload is enough to get a repaired version. The price is one short question to the server each time the app opens.

**"Online" can be a lie.** A phone on Wi-Fi says that it is online, also when the Wi-Fi leads nowhere. So the app doesn't believe it. When a request fails, it asks our server for the smallest answer there is. No answer at all means offline, and then the app goes on asking: after one second, then two, then four, and at last every half minute. An answer that takes long only means slow, and that is something else: telling people with a slow connection that they have none would be wrong, and annoying.

**Never change the app under somebody's hands.** A new version could simply load itself, but then the amount you were typing would be gone. So the new version waits beside the old one until you say yes, or until you open the app again. The offer also has its place: only on Home and in Me, where nobody types an amount, and at the end of the screen. If it pushed a "Pay" button up, your finger could land on "Update" instead. If you have the app open twice, the other one stays as it is and gets its own offer.

**A page and its files belong together.** The names of our files change with their content. During an update, a phone could get the old page with the new files, or the other way round, and show nothing at all. So the list of files also has a fingerprint of the page. If one piece doesn't fit, the phone doesn't use the new version. It keeps the old one and tries again later.

**Every kilobyte costs somebody money.** On a slow or expensive connection, the first visit decides whether people stay. We made it a fifth smaller, to about 199 kB, mostly by using the small edition of one package and packing the files tighter. When your first screen is finished, the service worker starts and fetches the rest of the app: about 54 kB more, so 253 kB in all. Both numbers have a limit now, and a check fails when one of them passes it. The code of other people, which rarely changes, is in a file of its own. So when we change a word, your phone copies most files from the version it already has. It fetches about 40 kB: what changed, the page and the new list of files. Everything together would be about 270.

## How we know it works

- **Installing.** A test installs the app in a real browser, opens it from there and checks that it has the whole screen. No program can press the buttons of an iPhone, so somebody has to try that part by hand.
- **Offline.** The tests cut the connection in different ways: no signal, Wi-Fi that leads nowhere, a very slow connection, and a server that is down. Only the first two may say "offline".
- **Nothing personal is kept.** A test opens every screen with a made-up name and phone number, then looks through the places where a page can keep something: the kept files, the storage, the databases and the cookies. Our code can't even use those places without a check complaining, except in the three files that need them.
- **New versions.** A stand-in for our server publishes a "next version" with new file names. The tests check that nothing changes until somebody asks, also with two tabs open, and that half a version is never kept. One of them publishes a version that breaks as it starts, then a repaired one, and reloads once.

## Try it yourself

- Open the app at <http://localhost:8080>, stop everything with `docker compose stop`, and reload the page. What still works?
- Start it again and watch the message disappear. You don't have to touch anything.
- In `drawing.ts`, change one number and run `pnpm brand`. How many files changed?
- Change a word in the app and run `docker compose up --build --wait` while the app is open. Why do you still see the old word? Reload the page. What changed, and which files did the browser fetch again?
