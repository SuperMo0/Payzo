# Every bank is reached in one way, built from public standards

Everything Payzo does with money goes through one small interface in the `Banks` module, and nothing outside it knows which bank is behind it. Three standards do the work: **ISO 20022** for the messages, **FAPI 2.0** for linking an account, and **JWT** for signatures. The test bank speaks the same three, so a real bank changes one connection and nothing else.

**A connection stands for one bank, or for a network with several.** Each linked account knows its bank and its connection.

## How a bank can connect

In December 2026 we found no bank in Syria with a public interface for this. So a bank has to do as little as possible:

1. **Our gateway,** the way we expect most often. The bank runs this program on its own server, beside its core system. To Payzo it speaks everything on this page. Of the core system it needs six simple things: find a person, read a balance, find a name, book, find a booking, list a day. The test bank is this gateway with a pretend core system.
2. **The bank's own interface,** if it has one. We adapt to it inside the connection.
3. **A network** that reaches several banks.

FAPI 2.0 and ISO 20022 built by the bank itself stay the goal. The gateway speaks the same, so a bank can replace it one day and Payzo doesn't notice.

## What a connection can do

Each connection lists what it can do, and the app offers only that.

| It can | If it can't, the person sees |
|---|---|
| Show the balance now | "Your bank doesn't show us your balance", and never an old number |
| Find the masked name for an account number | "We can't check whose account this is. Read the number once more." The limit for such a payment is lower |
| Say that money arrived at one of its banks: at once, in the daily report, or never. For that, our references have to travel with the money | "It has left your bank. The other bank is adding it" (`settled` in ADR 0005) |
| Move money at any hour | Before approving: when the money will move, or when to come back |
| Ask another bank to send money back | Staff ask outside the app. The person reads that it takes longer |
| Collect the shop fee | The shop gets a bill and pays it in the app |
| Let people sign in on the bank's page | The bank's page asks for the account number, and then for a code that the bank sends to the number it knows. If it knows none, the app says what to ask for at the branch |
| Name the person with a reference that is the same at every bank | Nothing. We know of no connection that can, see "Linking an account" |

A connection also says whether the bank wants its own confirmation (below), and which times it needs (ADR 0005).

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
- The bank masks the name before it sends it.
- Messages are checked against ISO's schemas, with DTDs and external entities off. Each bank's versions are settings.
- Only the connection turns ISO's decimal amounts into our hundredths and back.
- **The new lira has the same code as the old one,** `SYP`, and is worth 100 of them. So the shared checks (#59) send a known amount and read it back, to find a bank that still counts in the old one.

## The references, and what Payzo relies on

- **`EndToEndId`** is the payment's id, without hyphens, because the field holds 35 characters.
- **`UETR`** follows the payment from bank to bank. ISO wants a UUID of version 4, so it is a second id, saved with the payment.

ADR 0005 says when Payzo sends, sends again and asks. That is only safe if these rules hold. The test bank keeps all of them:

1. **A repeat moves no money.** It has known references and the same content: payer's account, recipient's account and bank, amount and currency. The message's id, its dates and its `jti` are new each time and don't count. With other content the bank refuses it.
2. **It knows an instruction before it confirms or starts it,** so it never says "I don't know it" about money that is about to move.
3. **It checks the time limit when it starts,** not only on arrival. What ran out in its queue is never carried out.
4. **It remembers a payment for at least 90 days.**
5. **Status and lines in an answer are from the same moment.**
6. **A final status stays:** `ACCC`, and `RJCT` or `CANC` unless it is about a repeat.
7. **A line has one reference** (`AcctSvcrRef`), the same in every message, answer and report.

A new connection counts as keeping none of them, until #59's checks have shown a rule or the bank has confirmed it in writing. This is who keeps them, and what Payzo does without:

| Rule | Our gateway: who keeps it | Where it doesn't hold, as it may in a bank's own interface or a network |
|---|---|---|
| 1 | The gateway, if the core system saves our reference together with the booking. If it can't, the gateway never books twice: when in doubt it says so, and people look | Payzo sends once and never again. It writes down that it sends before it does |
| 2, 3, 4 | The gateway | "I don't know it" never ends a payment. It stays `checking` and becomes a case |
| 5 | Only the core system can | Payzo asks for the status first, and for the lines after it |
| 6 | The gateway | This connection isn't used for payments |
| 7 | Only the core system can | Payzo doesn't book by itself what comes back after an ending. Two staff members do it from the report |

## Linking an account

Payzo is an OAuth client that keeps to the [FAPI 2.0 Security Profile](https://openid.net/specs/fapi-security-profile-2_0-final.html):

1. Payzo's server sends the request straight to the bank (RFC 9126), and the browser carries only a random reference to it.
2. The person signs in and approves on the bank's page.
3. The browser comes back with a code that works once, for a minute. Payzo checks that this person started this link and that the answer came from this bank (`iss`, RFC 9207), and swaps the code with its PKCE secret (RFC 7636).
4. Payzo proves with its certificate who it is (mutual TLS, RFC 8705). The bank's tokens only work together with it, so a stolen one is useless.
5. Payzo reads the bank's stable reference for the person (`sub` in [OpenID Connect](https://openid.net/specs/openid-connect-core-1_0.html)), the name and the account. It asks the bank whether the person's phone number matches, and gets yes or no.

**One account per person holds only within a bank.** Each bank has its own `sub`, so two banks can't tell us that two people are the same. Payzo can only make sure that a phone number has one account, and a person at one bank too. What somebody with two numbers gains is in the threat model (ABUSE-11).

Three permissions are asked for separately: reading the account, sending payments, and collecting the shop fee. The bank's tokens and the account numbers are encrypted as in ADR 0002, and tied to their customer or shop. A linked account that somebody moves to another customer in the database is useless there.

**Approving again at the bank** (forgotten PIN, lifting a freeze) is a new request with `max_age=0`. `auth_time` can't be earlier than the moment Payzo started the request (10 seconds for clocks that differ), and `sub` has to be the same person. So an old approval proves nothing.

**The gateway's side is OpenIddict** 7.10.1, so we don't write an OAuth server. Three of its defaults don't fit FAPI 2.0: a code lasts 5 minutes (set 60 seconds), a pushed request an hour (set 5 minutes), and refresh tokens change on every use (switch it off). And a refresh token lasts 14 days, so an unused link would die before the monthly fee: set a year, after which the person links again.

## The approval goes to the bank too

- **Face ID or fingerprint:** the challenge that the phone signs is at least 16 random bytes, as [Web Authentication](https://www.w3.org/TR/webauthn-3/#sctn-cryptographic-challenges) asks for, followed by a hash of what the person saw: account, recipient, amount and fee. So the signature shows later that this person approved exactly this. Payzo sends it beside the `pain.001`, in the same JWT, with everything needed to check it.
- **PIN:** there is no such proof. The message only says that Payzo checked the PIN, and when.
- **A bank can check it before it pays,** if it kept the passkey's public key when the person linked the account. A key that comes with the payment proves nothing against a Payzo that was taken over (BANK-9).
- **A bank may also want its own confirmation.** Then the person confirms on the bank's page after approving in Payzo. Until then the payment is `checking`, with a button that leads there. Without a confirmation the bank refuses it.

## Signatures

Every message, in both directions, travels inside a signed JWT (RFC 7519, signed as in RFC 7515 with ES256). It says who sent it (`iss`), for whom (`aud`), when (`iat`), until when it counts (`exp`, 5 minutes later), its own number (`jti`) and what it is (`typ`, RFC 8725), and it carries the ISO message as text. The receiver refuses what doesn't fit or ran out. A `jti` it has seen gets the first answer again.

**A bank can only speak about its own accounts.** The payer's bank says what left and what came back, and the recipient's bank says what arrived. Payzo compares the connection, the bank, both references, the amount and the currency with the payment. If one of them differs, nothing changes and a case opens.

Payzo keeps every message as it came, encrypted, with the public key that checked it, as proof of who said what. `docs/spec.md` says how long ("Names and privacy").

A bank's own interface may not sign anything. Then only the encrypted connection protects an answer, and what we keep is our word and not the bank's.

## Keys

**Our code uses keys only through a small interface of our own:** sign this, and give me the public key. Behind it is Google Cloud KMS during the test. For real money it is a hardware module (HSM) in a data centre in Syria; the central bank's [security rules](https://cb.gov.sy/guides/2/22) name such devices as an example (article 19). Neither ever hands a key out. On a developer's computer keys are marked `local-only`, and the server refuses such a key anywhere else.

**The two sides exchange public keys in one of two ways,** which is a setting of the connection:

- **By address.** Each side publishes a key set (RFC 7517) at an HTTPS address that is in the other side's settings. An address inside a message is never followed. Payzo fetches the set every 15 minutes, and at once for a key id it doesn't know, but at most once in 5 minutes. A set older than an hour doesn't count.
- **In person,** for a bank that can't publish an address. Each side reads the fingerprint of its key (RFC 7638) from its own screen, and the other compares it. Two staff members put it into the settings.

**Changing one:** the new key is there a day before it is used, and the old one stays for 7 days after its last use. **A stolen one** is taken out at once. By address, the other side stops believing it within an hour at most. One handed over in person counts until somebody calls the number that was agreed on that day, and two staff members take it out.

## Considered

- **HTTP Message Signatures** (RFC 9421). In December 2026 the .NET libraries for it are small. Microsoft's JWT library is already in ASP.NET Core.
- **Google's load balancer** for mutual TLS. It [can check certificates](https://docs.cloud.google.com/load-balancing/docs/mtls), but its rule alone [costs](https://cloud.google.com/load-balancing/pricing) about $18 a month.
- **DPoP** (RFC 9449) instead of mutual TLS. FAPI allows both, OpenIddict has only the second.
- **Keycloak in the gateway.** Its own pages would be Java inside Keycloak.
- **Direct debit** (`pain.008`) for the shop fee. A second kind of payment, for one bill a month.

## Consequences

- **Mutual TLS needs something in front of the gateway that checks certificates.** That is Caddy, on a developer's computer and in the cloud. #58 decides where it runs. It throws away a certificate header that comes from outside, and the gateway can't be reached around it.
- **We give a program to banks,** so we have to keep it safe and up to date at each of them (#59).
- **Nothing public describes how to connect to the planned national system.** It would be one more connection. Where a connection is weaker than this page, the threat model says what that opens.
