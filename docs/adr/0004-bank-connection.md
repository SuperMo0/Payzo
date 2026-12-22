# Every bank is reached in one way, built from public standards

Everything Payzo does with money goes through a bank. One small interface in the `Banks` module does it, and nothing outside that interface knows which bank is behind it. Three standards do the work: **ISO 20022** for the messages, **FAPI 2.0** for linking an account, and **JWT** for signatures. The test bank speaks the same three, so a real bank changes one connection and nothing else.

## The messages

Payzo isn't a bank. It passes on what a bank's customer wants, so it uses the messages between a customer and a bank. What banks then send each other isn't ours, but it helps to know its name.

| What Payzo does | Payzo and the bank | Between banks |
|---|---|---|
| Send a payment | `pain.001` | `pacs.008` |
| Hear how it went | `pain.002` | `pacs.002` |
| Hear that money came back | `camt.054` | `pacs.004` |
| Ask for a recall, and get the answer | `camt.055`, then `camt.029` | `camt.056`, then `camt.029` |
| Read a balance | `camt.060`, then `camt.052` | |
| Find the masked name for an account number | `acmt.023`, then `acmt.024` | |
| Fetch a day's statement | `camt.053` | |
| Collect the monthly shop fee | `pain.001` | `pacs.008` |

- Payzo asks about a payment again with its reference, and the answer is a `pain.002`.
- The bank masks the name before it sends it. Payzo never learns the full name of somebody who isn't its customer.
- The version of each message is a setting for each bank. Messages are checked against ISO's schemas, with DTDs and external entities off.
- ISO writes amounts with a decimal point, and we count hundredths. Only the connection turns one into the other.
- **The new lira has the same code as the old one,** `SYP`, and is worth 100 of them. A bank that still counts in old lira would be wrong by a factor of 100. So the shared checks (#59) send a known amount and read it back from the statement.

## The references that make repeating safe

- **`EndToEndId`** is Payzo's own reference for the payment: its id as 32 characters without hyphens, because the field holds 35 and a UUID with hyphens has 36.
- **`UETR`** follows the payment from bank to bank. ISO wants a UUID of version 4 there, so it is a second id, made and saved with the payment.

An instruction with a known reference and the same content is the same instruction: the bank answers with what it already did. With other content it is refused. A bank that says it doesn't know a reference gets the same instruction again. A bank has to remember references for at least 90 days.

## Linking an account

Payzo is an OAuth client that keeps to the [FAPI 2.0 Security Profile](https://openid.net/specs/fapi-security-profile-2_0-final.html), the version of OAuth made for banks:

1. Payzo's server sends the request straight to the bank (RFC 9126). The browser only carries a random reference to the bank's page, so nothing personal is in the address.
2. The person signs in and approves on the bank's page.
3. The browser comes back with a code that works once, for a minute. Payzo checks that this person started this link, that the answer came from this bank (`iss`, RFC 9207), and swaps the code with its PKCE secret (RFC 7636).
4. The bank only accepts its tokens from somebody who also shows Payzo's certificate (mutual TLS, RFC 8705). A stolen token is useless without it.
5. Payzo reads the bank's stable reference for the person (`sub` in [OpenID Connect](https://openid.net/specs/openid-connect-core-1_0.html)), the name and the account. It asks the bank whether the person's phone number matches, and gets yes or no.

Three permissions are asked for separately: reading the account, sending payments, and collecting the shop fee. The bank's tokens are encrypted as in ADR 0002.

**Approving again at the bank** (forgotten PIN, lifting a freeze) is a new request with `max_age=0`. Payzo checks that `auth_time` is from this minute and that `sub` is the same person. An approval from last week proves nothing.

**The test bank's side is OpenIddict** 7.10.1, so we don't write an OAuth server. It has pushed requests, PKCE, `iss` and mutual TLS. Three of its defaults are too loose for FAPI 2.0: a code lasts 5 minutes (set 60 seconds), a pushed request an hour (set 5 minutes), and refresh tokens change on every use (switch it off). OpenIddict's client can do Payzo's side.

## Signatures

Every message, in both directions, travels inside a signed JWT (RFC 7519, signed as in RFC 7515 with ES256). It says who sent it (`iss`), for whom (`aud`), when (`iat`), until when it counts (`exp`, 5 minutes later) and its own number (`jti`), and it carries the ISO message as text. `typ` says what it is, so no other token passes for one (RFC 8725).

The receiver refuses a wrong signature, sender, receiver or type, and anything that ran out. A `jti` it has seen gets the first answer again. A bank that repeats a message later signs it anew; the references inside stay the same, and ADR 0005 says why the result does too.

Payzo keeps every message as it came, encrypted, as proof of who said what. #61 decides for how long.

**Keys.** Each side publishes its public keys as a key set (RFC 7517) at an HTTPS address that is in the other side's settings. An address inside a message is never followed.

- **Changing one:** publish the new key a day before using it, and keep the old one for 7 days after its last use. An unknown key id makes the other side fetch the set again, at most once in 5 minutes.
- **A stolen one** is taken out at once. What it signed is then refused and has to be sent again.
- **Ours** are in Google Cloud KMS, which signs without ever handing a key out. On a developer's computer they are marked `local-only`, and the server refuses such a key anywhere else.

## Considered

- **`pacs.008` and `pacs.002` ourselves.** Those are for banks inside a clearing system. If the national network wants them, its connection translates.
- **HTTP Message Signatures** (RFC 9421). A good fit, but in December 2026 the .NET libraries for it are small. Microsoft's JWT library is part of what ASP.NET Core already uses.
- **DPoP** (RFC 9449) instead of mutual TLS. FAPI allows both, OpenIddict has only the second.
- **Keycloak as the test bank's server.** It supports FAPI 2.0 as well. But the test bank needs its own pages and one-tap accounts, which would be Java inside Keycloak.
- **Direct debit** (`pain.008`) for the shop fee. A second kind of payment with endings of its own, for one bill a month.

## Consequences

- **Mutual TLS needs something in front of the test bank that checks certificates.** Locally that is Caddy. We found no sign that Cloud Run does it; Google's [load balancer](https://docs.cloud.google.com/load-balancing/docs/mtls) can. #58 chooses. The test bank must never believe a certificate from a header that anybody could send.
- **Nothing public describes the national network's connection.** What a real bank does differently stays inside its connection. Where it is weaker than this page, the threat model has to say what that opens.
