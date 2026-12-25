# 14. Checks that failed by chance

Ticket [#95](https://github.com/SuperMo0/Payzo/issues/95)

## What it does

Before a change is merged, GitHub tests it. Two of these checks sometimes turned red although nothing was wrong with the change:

- The browser tests gave up before the first test had started, because a download took 17 minutes.
- ZAP, which looks for security mistakes, took random digits for the number of a bank card.

A check that is red by chance does more harm than the time it costs. People learn to press "try again" without reading, and one day they do that with a real mistake.

## The slow download

The tests need browsers: Chromium, and WebKit, the engine of Safari. A browser on Linux also needs many small parts of the system, such as fonts and what plays a video. For WebKit, 187 of them were missing on GitHub's computers, and we fetched them again for every run. The browsers themselves took 12 seconds. The parts came from another server, and on a bad day that one was very slow.

**An image instead of a shopping list.** Playwright, the tool that drives the browsers, publishes a finished image: a small Linux with the browsers and every part they need. We now fetch that one thing, from another server, and run the tests in it. It takes less than 20 seconds.

**Why not keep the downloads for the next time?** That is called a **cache**. Playwright advises against it, because the parts of the system can't be kept in a simple way. And whenever the cache is empty, for example after an update, somebody has to wait for the slow server again.

**Nothing else comes from the image.** An image that runs is called a **container**, and it is closed off from the computer around it. But our browser tests start the whole of Payzo with Docker, stop a server in the middle and look into its log. In a container there is no Docker, and `localhost` means the container itself. So `.github/browsers/compose.yaml` lends it what the tests need from outside: the network, Docker, Node and our files. The browsers have the same versions as before.

**The fingerprint.** A name such as `v1.66.1` can be moved to another image at any time. So behind the name stands the fingerprint of exactly the one we tried, `sha256:…`. If a single byte differs, Docker refuses it.

**Two versions that belong together.** Playwright works only with the browsers of its own version. The tests name that version in one file and the image in another, and Dependabot, which suggests updates, changes them in two pull requests. A small test, `scripts/playwright-version.test.mjs`, turns red if one comes without the other.

## A card number that wasn't one

Before somebody gets a code, their phone solves a sum, so that robots have to work for each code ([page 7](07-codes-and-robots.md)). The sum is made of long random numbers. ZAP looks for card numbers in the answers of our server. That is useful, because a card number must never be there. But if you throw enough dice, some of them will look like a card.

We could have switched the rule off. Then ZAP would also be silent on the day a real card number shows up somewhere. So the rule is left aside **only for the address of the sum**, and counts everywhere else.

Every exception needs a written reason, and `scripts/security-exceptions.mjs` checks that it is there. It now knows this kind too. It accepts one rule and one whole address, and never a pattern that could fit many. ZAP takes everything at the end of such a line for the address, so the reason stands in the line above.

## How we know it works

The same 241 tests in the app and 83 in the gallery ran before and after, name by name. Then we planted mistakes, looked at what turned red, and took them back:

- **A card number at two addresses:** in the sum, and at one where nothing is allowed. ZAP named only the second.
- **The image of Playwright 1.66.0 beside the tests of 1.66.1.** The small test noticed, and Playwright refused to start and named both versions.

The card number needed three tries. First the web server never gave it out, and then it gave it out as plain text, which this rule of ZAP doesn't read. Both times ZAP stayed green. It would have been easy to believe that the rule was off everywhere, or that all was well. **A check that stays green proves something only if you know that it saw the mistake.**

## Later: three computers instead of one

Ticket [#105](https://github.com/SuperMo0/Payzo/issues/105)

Each new screen brings new browser tests. When they needed 16 minutes, with a limit of 20, we had three choices: allow more time, leave tests out, or use more computers. GitHub lends us many at once. Two of them take half of the tests each. That is called **sharding**.

**The trap.** One test stops our servers on purpose, to see what the app says then. So it waits for all others. Playwright never divides tests that somebody waits for. We tried it with a few made-up tests: told to do "half 1 of 2", it ran everything, and in "half 2 of 2" nothing. Everything was green, and no faster. So that one test has a third computer to itself, and nobody waits any more.

**What could go wrong now.** If somebody adds a new group of tests and forgets to give it to a computer, it never runs. And a test that never runs never turns red. So `scripts/browser-test-parts.test.mjs` compares the two lists.

There is still one check called "Browser tests". It is green only if all three computers are.

## And the server's tests

Ticket [#107](https://github.com/SuperMo0/Payzo/issues/107)

The server's tests came close to their limit too: 13 of 15 minutes. xUnit, the tool that runs them, has no sharding, but it can choose tests by their **namespace**, the folder that their code belongs to. So one computer takes the payments, one the banks, and one all the rest. A fourth looks at the code itself: does it build, is it tidy, and may we use its packages? "Server" is green only if all four are.

"All the rest" is written as "neither payments nor banks". That is on purpose: whoever adds a new kind of test doesn't have to name it anywhere, and it still runs. The one thing that can go wrong is that the two sides don't fit, for example if a part is taken out and the rest still leaves it aside. `scripts/server-test-parts.test.mjs` notices that.

## A door that somebody else took

Ticket [#111](https://github.com/SuperMo0/Payzo/issues/111)

Our tests start small banks and servers, many at the same time on one computer. Each listens at a **port**, a numbered door. Now and then one said "address already in use", and the check was red by chance.

The tests had asked the system: "give me a free door". They had closed it again, prepared the bank for a moment, and then opened the same door. But the system gives doors from the same row to everybody who goes *out*, for example each time a test talks to the database. In that moment, somebody else could walk through ours.

So now the tests take their doors from another row, from 20,000 to 29,999. On Linux, the system gives away only those from 32,768 on. And we count upwards, so that two tests never get the same one. **"Is it free?" is a question about now. If you need it later, you have to make sure that nobody can take it until then.**

We could also have let a test try again when a door is taken. That would have hidden the mistake and not removed it.

## Try it yourself

- Open `deploy/zap/rules.tsv`, delete the reason above the last line, and run `node scripts/security-exceptions.mjs`. What does it say? Then put the reason back, and end the address with `.*` instead of `$`.
- Open a run of "Browser tests" on GitHub. How long does "Get the browsers" take?
- On Linux, run `cat /proc/sys/net/ipv4/ip_local_port_range`. That is the row of the system on your computer.
- Take the line `tests: --project outage --no-deps` out of `.github/workflows/ci.yml` and run `node --test scripts/browser-test-parts.test.mjs`. Then put it back.
