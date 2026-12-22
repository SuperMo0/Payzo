# People stay signed in with a token that changes on every use

The app holds a signed access token in its memory for five minutes, and nothing else. A longer-lived token is in a cookie that no script can read (`__Host-`, `HttpOnly`, `Secure`, `SameSite=Strict`), and the endpoints that read it refuse requests from other sites. Each use swaps it for a new one. If an old one comes back, two people have it and one of them stole it: that phone is signed out, and the others of the same customer stay signed in.

Every request also asks the database whether the session is still there. So signing out counts at once, not after five minutes.

## When is a token old?

The strict rule, "each token works once", would sign out honest people. A phone on a weak connection asks for a new token, the answer gets lost, and all it has is the one it used. Two tabs do the same when they open together. So a token gets old only when **a newer one is used**, which proves that the newer one arrived. For another 15 seconds it is still accepted, for a request that was already on its way.

What this costs:

- A thief who uses a stolen token before its owner does gets in, as with every such scheme. The next time the other one of the two comes, the theft is noticed, and both are out.
- Within those 15 seconds, thief and owner can both get a new token. The theft is then noticed a renewal or two later.
- Old tokens are deleted, so a made-up one looks like an old one and ends the session too. That takes the ids of both the customer and the session, which only that phone has.

## An app on the home screen

When somebody adds a site to the Dock of a Mac, [Safari copies the site's cookies](https://webkit.org/blog/14445/webkit-features-in-safari-17-0/) to the new app, and nothing else that it keeps. iPhones are said to do the same [since iOS 17.2](https://firt.dev/notes/pwa-ios/). Safari and the app would then hold the same token. After a few renewals one of them comes with an old one, and both are signed out.

So whoever signs in leaves a note in the browser's storage, which isn't copied. It says that somebody signed in here, and not who. An installed app that has a cookie but no note doesn't use the cookie, and asks for a sign-in. That gives it a session of its own, and Safari's goes on. The server's check for stolen tokens stays exactly as strict, because it knows nothing of this.

The cost is that people sign in once more after installing. The server could instead give the app a session in exchange for the copied token, but a thief with a stolen one could ask for the same, and nobody would notice. No real iPhone has tested this yet. If one copies the note too, both are signed out after a while.

## How long

A phone that didn't open Payzo for 30 days is signed out, and every phone after 90 days. Both are settings. NIST's advice for this level (SP 800-63B-4, AAL2) is to sign in again after an hour without use, and after a day in any case. We depart from it because few people would type a code from a message every day. Instead, #31 locks the app after five minutes, and every payment will need its own approval (#24). Until #31 is there, whoever holds an unlocked phone is in.

## Considered

- **Keeping the tokens in the browser's storage.** Every script on the page could read them.
- **Sessions in Redis.** It keeps only what may be lost, and a restart would sign everybody out.
- **Only a cookie, without an access token.** Simpler, and about as safe with these cookies. But the spec (#24) asks for access that lasts five minutes and is kept in memory only.
- **Making each tab wait for its turn.** It helps with tabs, not with lost answers.
