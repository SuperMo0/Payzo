# 2. Security checks

Ticket [#26](https://github.com/SuperMo0/Payzo/issues/26)

## What it does

Every change to Payzo is now checked for security mistakes before it is merged. No single tool finds everything, so several look at different things. They are free because the repository is public.

| Check | What it looks at | When |
| --- | --- | --- |
| **CodeQL** | Our own code. It follows data through the program, for example from a web address into a database question. | Every pull request, and weekly |
| **Dependency review** | Packages that a pull request adds: known weaknesses, and licences that don't suit us. | Every pull request |
| **NuGet** and `server-licences` | The same for all of the server's packages, because GitHub sees only some of them. | Every pull request |
| **ZAP** | The running app. It visits the app and reads each answer the way an attacker would. | Every pull request, and weekly |
| **Grype** | Our container images: the programs and system libraries inside them. | Every pull request, and weekly |
| **zizmor** | The checks themselves: the workflow files that run on GitHub. | Every pull request, and weekly |
| **Secret scanning** | Keys of well-known services, such as a cloud provider. GitHub refuses the push. It doesn't recognise an ordinary password. | Every push |
| **Dependabot** | New versions of what we use. It opens the pull requests by itself. | Weekly |
| **OpenSSF Scorecard** | How safely the whole project is run, as a list of marks. | Weekly |

Dependabot and Scorecard only advise, and secret scanning acts before there is a pull request. The others turn the pull request red when they find something serious.

## Ideas worth knowing

**Most of an app is written by strangers.** Payzo uses almost 500 packages, and our own code is a small part of the whole. A package that was safe yesterday can have a known weakness today, which is why some checks also run weekly when nothing has changed.

**Exact versions of actions.** A workflow uses small programs from other people, called actions. A name such as `v7` can be moved to different code at any time. In March 2026 that happened to a popular security scanner: attackers moved its version names to code that stole passwords. So we name each action by the fingerprint of its exact code. Dependabot suggests the next one.

**Rules for the browser.** ZAP's first visit found that our app gave the browser no rules. Now each answer carries some, written in `web/Caddyfile`:

- Load scripts, styles and data only from Payzo's own address. If somebody manages to slip a script into a page, the browser ignores it. This rule is called a **Content Security Policy**.
- Don't show Payzo inside another site, where people could be tricked into pressing a hidden button.
- Refuse what could spy on a person or reach their devices: the microphone, the location, the motion sensors, reading what they copied and more. The camera, Face ID, copying a text and keeping the screen on are allowed, but only on our own pages.
- Never keep the API's answers, because they can hold personal data.
- Once the app has its real address, never open it without HTTPS. This rule is called **HSTS**.

**Looking is not attacking.** ZAP can also send real attacks. We use only the kind of scan that looks, and only on a copy that starts for the test and then disappears.

**A signed list of contents.** When we release a version, each image gets a list of everything inside it, called an **SBOM**, like the ingredients on a packet of food. It also gets a signature that says which workflow built it, from which code. Later, before a version goes live, we can check that it really came from here and that nobody swapped it. "It has a signature" is not enough for that: any workflow in the repository can sign, also one in a pull request. So the check must ask for the right workflow and the right version. And the job that signs is separate from the one that builds, because building runs the code of strangers.

**Accepting a finding.** Sometimes a finding is real, but can't hurt us. Then we write down why. For example, the web server Caddy contains a part that reads web pages slowly if they are hostile. Payzo never uses that part. A small script, `scripts/security-exceptions.mjs`, fails if a reason is missing in our files. It can't see CodeQL's: those findings are dismissed on GitHub's own page, so there the person who does it must write the reason.

## How we know it works

A check that never fails might be broken. So each check that can stop a pull request was shown a planted problem, on a branch that was never merged, and had to find it.

Two didn't:

- CodeQL walked past the mistake planted in the server, which let anybody change a database question. It only looks behind endpoints that are written in a certain way, and ours wasn't. We changed that, and CodeQL found the mistake. A test, `CodeScanTests`, now fails if somebody writes an endpoint in any other way.
- Dependency review sees only the server packages that we chose ourselves, and not their versions. It doesn't see the ones that those bring along. NuGet already refused any with a known weakness, but nobody looked at the licences of the hidden ones. A script, `scripts/server-licences.mjs`, now does.

The browser tests in `web/e2e/tests/browser-rules.spec.ts` try to break the browser's rules, for example by adding a script to the page.

## Try it yourself

- Start the app, run `docker compose run --rm zap`, and open `deploy/zap/report.html`.
- Remove the line with `X-Content-Type-Options` from `web/Caddyfile`, start the app again with `docker compose up --build --wait`, and repeat. What does ZAP say now?
- Open the **Security** tab of the repository on GitHub to see what the checks have found so far.
