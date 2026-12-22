# 2. Security checks

Ticket [#26](https://github.com/SuperMo0/Payzo/issues/26)

## What it does

Every change to Payzo is now checked for security mistakes before it can be merged. No single tool finds everything, so several look at different things. They are free because the repository is public.

| Check | What it looks at | When |
| --- | --- | --- |
| **CodeQL** | Our own code. It follows data through the program, for example from a web address into a database question. | Every pull request, and weekly |
| **Dependency review** | Packages that a pull request adds: known weaknesses, and licences that don't suit us. | Every pull request |
| **ZAP** | The running app. It visits the app and reads each answer the way an attacker would. | Every pull request, and weekly |
| **Grype** | Our container images, with everything inside them. | Every pull request, and weekly |
| **zizmor** | The checks themselves: the workflow files that run on GitHub. | Every pull request, and weekly |
| **Secret scanning** | Passwords and keys. GitHub refuses the push. | Every push |
| **Dependabot** | New versions of what we use. It opens the pull requests by itself. | Weekly |
| **OpenSSF Scorecard** | How safely the whole project is run, as a list of marks. | Weekly |

Two of them only advise: Dependabot and Scorecard. The others turn the pull request red when they find something serious.

## Ideas worth knowing

**Most of an app is written by strangers.** Payzo has about 400 packages, and our own code is a small part of the whole. A package that was safe yesterday can have a known weakness today, which is why some checks also run weekly when nothing has changed.

**Exact versions of actions.** A workflow uses small programs from other people, called actions. A name such as `v7` can be moved to different code at any time. In March 2026 that happened to a popular security scanner: attackers moved its version names to code that stole passwords. So we name each action by the fingerprint of its exact code. Dependabot suggests the next one.

**Rules for the browser.** ZAP's first visit found that our app gave the browser no rules. Now each answer carries some, written in `web/Caddyfile`:

- Load scripts, styles and data only from Payzo's own address. If somebody manages to slip a script into a page, the browser ignores it. This rule is called a **Content Security Policy**.
- Don't show Payzo inside another site, where people could be tricked into pressing a hidden button.
- Allow the camera and Face ID, and refuse the microphone, the location and the rest.
- Never keep the API's answers, because they can hold personal data.
- Once the app has its real address, never open it without HTTPS. This rule is called **HSTS**.

**Looking is not attacking.** ZAP can also send real attacks. We use only the kind of scan that looks, and only on a copy that starts for the test and then disappears.

**A signed list of contents.** When we release a version, each image gets a list of everything inside it, called an **SBOM**, like the ingredients on a packet of food. It also gets a signature that says which workflow built it, from which code. Later, before a version goes live, we can check that it really came from here and that nobody swapped it.

**Accepting a finding.** Sometimes a finding is real, but can't hurt us. Then we write down why, next to the finding, and a check fails if the reason is missing. For example, the web server Caddy contains a part that reads web pages slowly if they are hostile. Payzo never uses that part.

## How we know it works

A check that never fails might be broken. So each check that can stop a pull request was shown a planted problem, on a branch that was never merged, and had to find it.

One didn't. CodeQL walked past the mistake planted in the server, which let anybody change a database question. It can't look behind an endpoint that is written in a certain way, and that was how we wrote ours. We changed that, and CodeQL found the mistake. A test, `CodeScanTests`, now fails if somebody goes back to the old way.

The browser tests in `web/e2e/tests/browser-rules.spec.ts` try to break the browser's rules, for example by adding a script to the page.

## Try it yourself

- Start the app, run `docker compose run --rm zap`, and open `deploy/zap/report.html`.
- Remove the line with `X-Content-Type-Options` from `web/Caddyfile`, start the app again with `docker compose up --build --wait`, and repeat. What does ZAP say now?
- Open the **Security** tab of the repository on GitHub to see what the checks have found so far.
