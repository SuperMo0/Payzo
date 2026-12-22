# Every bank is reached in one way, built from public standards

Everything Payzo does with money goes through a bank. One small interface in the `Banks` module does it, and nothing outside that interface knows which bank is behind it. Three standards do the work: **ISO 20022** for the messages, **FAPI 2.0** for linking an account, and **JWT** for signatures. The test bank speaks the same three, so a real bank changes one connection and nothing else.

## The messages

Payzo isn't a bank, so it uses the messages between a customer and a bank (`pain`, `camt`), not those between banks (`pacs`).

| What Payzo does | Messages |
|---|---|
| Send a payment, or collect the monthly shop fee | `pain.001` |
| Hear how it went | `pain.002` |
| Ask how a payment stands | A question of our own, then `pain.002` and `camt.052` |
| Hear that money came back | `camt.054` |
| Ask for a recall, and get the answer | `camt.055`, then `camt.029` |
| Read a balance | `camt.060`, then `camt.052` |
| Find the masked name for an account number | `acmt.023`, then `acmt.024` |
| Compare with the bank's books | `camt.053` for a finished day, `camt.052` for today |

- **Asking how a payment stands.** We found no ISO message for a customer who asks that (`pacs.028` is between banks). So our question is a signed JWT with the payment's two references. The bank's signed answer has the status now and the lines it booked for this payment, or says that it doesn't know the reference. It names the question's `jti`, and counts only as the reply to that question.
- **The bank's books** come as one report for each bank, with only the lines of Payzo's payments, never a customer's whole statement.
- A message about a payment we don't know opens a case.
- The bank masks the name before it sends it. Payzo never learns the full name of somebody who isn't its customer.
- Messages are checked against ISO's schemas, with DTDs and external entities off. Each bank's versions are settings.
- Only the connection turns ISO's decimal amounts into our hundredths and back.
- **The new lira has the same code as the old one,** `SYP`, and is worth 100 of them. So the shared checks (#59) send a known amount and read it back, to find a bank that still counts in the old one.

## The references, and what Payzo relies on

- **`EndToEndId`** is the payment's id, without hyphens, because the field holds 35 characters.
- **`UETR`** follows the payment from bank to bank. ISO wants a UUID of version 4, so it is a second id, saved with the payment.

ADR 0005 says when Payzo sends, sends again and asks. That is only safe if a bank keeps to these rules. The test bank does, and #59 checks every other one:

1. **A repeat moves no money.** It has known references and the same content: payer's account, recipient's account and bank, amount and currency. The message's id, its dates and its `jti` are new each time and don't count. With other content the bank refuses it.
2. **It knows an instruction before it confirms or starts it,** so it never says "I don't know it" about money that is about to move.
3. **It checks the time limit when it starts,** not only on arrival. What ran out in its queue is never carried out.
4. **It remembers a payment for at least 90 days.**
5. **Status and lines in an answer are from the same moment.**
6. **A final status stays:** `ACCC`, and `RJCT` or `CANC` unless it is about a repeat.
7. **A line has one reference** (`AcctSvcrRef`), the same in every message, answer and report.

## Linking an account

Payzo is an OAuth client that keeps to the [FAPI 2.0 Security Profile](https://openid.net/specs/fapi-security-profile-2_0-final.html):

1. Payzo's server sends the request straight to the bank (RFC 9126). The browser carries only a random reference to it.
2. The person signs in and approves on the bank's page.
3. The browser comes back with a code that works once, for a minute. Payzo checks that this person started this link, that the answer came from this bank (`iss`, RFC 9207), and swaps the code with its PKCE secret (RFC 7636).
4. Payzo proves with its certificate who it is (mutual TLS, RFC 8705), one of the two ways FAPI allows. The bank's tokens only work together with that certificate, so a stolen one is useless.
5. Payzo reads the bank's stable reference for the person (`sub` in [OpenID Connect](https://openid.net/specs/openid-connect-core-1_0.html)), the name and the account. It asks the bank whether the person's phone number matches, and gets yes or no.

Three permissions are asked for separately: reading the account, sending payments, and collecting the shop fee. The bank's tokens and the account numbers are encrypted as in ADR 0002, and tied to their customer or shop. A linked account that somebody moves to another customer in the database is useless there.

**Approving again at the bank** (forgotten PIN, lifting a freeze) is a new request with `max_age=0`. `auth_time` can't be earlier than the moment Payzo started the request (10 seconds for clocks that differ), and `sub` has to be the same person. So an old approval proves nothing, and nobody is refused for being slow.

**The test bank's side is OpenIddict** 7.10.1, so we don't write an OAuth server. It has pushed requests, PKCE, `iss` and mutual TLS. Three of its defaults don't fit FAPI 2.0: a code lasts 5 minutes (set 60 seconds), a pushed request an hour (set 5 minutes), and refresh tokens change on every use (switch it off). And a refresh token lasts 14 days, so an unused link would die before the monthly fee: set a year, after which the person links again. OpenIddict's client can do Payzo's side.

## Signatures

Every message, in both directions, travels inside a signed JWT (RFC 7519, signed as in RFC 7515 with ES256). It says who sent it (`iss`), for whom (`aud`), when (`iat`), until when it counts (`exp`, 5 minutes later) and its own number (`jti`), and it carries the ISO message as text. `typ` says what it is, so no other token passes for one (RFC 8725).

The receiver refuses a wrong signature, sender, receiver or type, and anything that ran out. A `jti` it has seen gets the first answer again.

**A bank can only speak about its own payments.** Payzo compares the sender with the bank that got the instruction, and both references, the amount and the currency with the payment. If one of them differs, nothing changes and a case opens.

Payzo keeps every message as it came, encrypted, with the public key that checked it, as proof of who said what. A name can't be taken out of a signed message, so closing an account doesn't delete these. #61 sets how long they are kept, and the app says so when somebody closes their account.

**Keys.** Each side publishes its public keys as a key set (RFC 7517) at an HTTPS address that is in the other side's settings. An address inside a message is never followed. Payzo fetches the set every 15 minutes, and one that is older than an hour doesn't count any more.

- **Changing one:** publish the new key a day before using it, and keep the old one for 7 days after its last use. A key id that the other side doesn't know makes it fetch the set at once, but at most once in 5 minutes.
- **A stolen one** is taken out at once. The other side stops believing it within 15 minutes, or an hour if it can't fetch the set. What it signed and wasn't read by then has to be sent again.
- **Ours** are in Google Cloud KMS, which signs without ever handing a key out. On a developer's computer they are marked `local-only`, and the server refuses such a key anywhere else.

## Considered

- **HTTP Message Signatures** (RFC 9421). In December 2026 the .NET libraries for it are small. Microsoft's JWT library is already in ASP.NET Core.
- **Google's load balancer** for mutual TLS. It [can check certificates](https://docs.cloud.google.com/load-balancing/docs/mtls), but its rule alone [costs](https://cloud.google.com/load-balancing/pricing) about $18 a month.
- **DPoP** (RFC 9449) instead of mutual TLS. FAPI allows both, OpenIddict has only the second.
- **Keycloak as the test bank's server.** The test bank's own pages and one-tap accounts would be Java inside Keycloak.
- **Direct debit** (`pain.008`) for the shop fee. A second kind of payment, for one bill a month.

## Consequences

- **Mutual TLS needs something in front of the test bank that checks certificates.** That is Caddy, on a developer's computer and in the cloud. #58 decides where it runs. It throws away a certificate header that comes from outside, and the test bank can't be reached around it.
- **Nothing public describes the national network's connection.** What a real bank does differently stays inside its connection. Where it is weaker than this page, the threat model has to say what that opens.
