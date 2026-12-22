# Signing in is built from standard tools, and only the steps before it are ours

**OpenIddict** is our OAuth 2.0 server: it makes, stores, checks and revokes tokens. **ASP.NET Core Identity** keeps accounts, checks PINs and counts wrong ones, and has the passkeys that #35 needs. **ASP.NET Core Data Protection** encrypts (ADR 0002). In the app, **oauth4webapi** speaks OAuth.

## The flow

1. Our own steps: phone number, code, then a PIN, or age and a new PIN. The last one marks this sign-in as done, for one minute.
2. The app opens `/api/v1/connect/authorize` with a PKCE challenge and a `state`. The server sends the browser back to `/signed-in` with a code behind a `#`, which browsers never send to a server.
3. The app swaps the code and its PKCE secret for an access token. The refresh token goes only into a cookie, never into the answer.

| What | Where | How long |
|---|---|---|
| Access token: a signed JWT with ids only (RFC 9068) | The app's memory | 5 minutes |
| Refresh token: a random text | Cookie `__Host-Http-payzo-session`, which no script can read | 30 days unused, 90 at most |
| One sign-in on one phone (an OpenIddict "authorization") | PostgreSQL | Until sign-out or its end |

Every request asks the database whether its sign-in still counts, so signing out works at once on every copy of the server.

## What stays ours, and why

- **The steps for phone, code and age.** Identity needs an account before it can send a code, and its codes allow any number of tries. Ours belong to one browser, work once and allow five tries.
- **The refresh token in a cookie:** two event handlers. OAuth puts it in the answer, where scripts could read it.
- **The pause that doubles after each wrong PIN.** Identity always locks for the same time, and loses count of guesses that arrive together. So each try is counted before the PIN is checked, with the row locked.
- **Argon2id for PINs**, inside Identity's `IPasswordHasher`, with 64 MiB and 3 passes (the second choice of RFC 9106, but in one lane, because libsodium has no more). .NET 11 has no Argon2, and Identity's PBKDF2 is easier to attack with graphics cards.
- **Which PINs are too easy:** patterns such as 123456 or 121212, a part of the person's own number, and a short list of shapes on a keypad. We wrote that list ourselves: we know of no standard one for six digits, and `zxcvbn` judges passwords.
- **How many codes a number gets:** a plain counter in Redis for each hour of the clock. So up to 10 codes can come close together where two hours meet; #30 adds limits for a day. .NET's own limiter counts in one copy's memory, and `RedisRateLimiting` is small and can't give back a code that was never sent.

## Choices

- **OAuth at all.** RFC 10017 (7.1) says one app on one address often doesn't need it. We do it because #50 brings a second app, and a tested library replaces our own code.
- **A used refresh token ends the sign-in** (RFC 9700, 4.14.2), after OpenIddict's 30 seconds of patience. The price: if an answer gets lost and the app asks again later than that, the person has to sign in again.
- **What a thief can still do.** Somebody who copied the cookie and renews within 30 seconds of the owner isn't noticed. They stay in until the owner signs out, or for 90 days at most.
- **A script that gets into the page** can use the app while it is open. RFC 10017 (6.3.4.3) advises against OAuth in the browser for sensitive apps, because such a script could also take the refresh token or quietly start a new sign-in. Here it can do neither: it can't read the cookie, and step 2 needs a PIN from the last minute.
- **Signing in again keeps the old sign-in**, although ASVS 7.2.4 wants it ended. An app on an iPhone's home screen starts with Safari's cookies and signs in for itself, and ending the copied one would sign Safari out.
- **30 and 90 days** are longer than NIST advises (SP 800-63B-4). Few people would type a code every day, #31 locks the app after five minutes, and every payment needs its own approval.
- **Five wrong PINs pause signing in** for 15 minutes, then twice as long each time, up to a day. #24 wants five to lock payments: that comes with #31 and #34, and #43 opens it again.
- **OpenIddict's tables have no row-level security** (ADR 0001).
- **No metadata document** (RFC 9700, 2.6): the only app has these addresses built in.

Cookies and requests from other sites follow RFC 10017 (6.1.3.2 and 6.1.3.3), and tokens RFC 8725.
