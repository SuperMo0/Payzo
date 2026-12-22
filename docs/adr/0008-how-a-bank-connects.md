# A bank connects in the way that is easiest for it

ADR 0004 says what Payzo and a bank speak. This page says how a bank gets there, and what people see where it can do less. In December 2026 we found no bank in Syria with a public interface for this, so a bank has to do as little as possible.

**A connection stands for one bank, or for a network with several.** Each linked account knows its bank and its connection.

## Three ways

1. **Our gateway,** the way we expect most often. The bank runs this program on its own server, beside its core system. To Payzo it speaks everything in ADR 0004. Of the core system it needs six simple things: find a person, read a balance, find a name, book, find a booking, list a day. The test bank is this gateway with a pretend core system.
2. **The bank's own interface,** if it has one. We adapt to it inside the connection.
3. **A network** that reaches several banks, such as the planned national one. Nothing public describes yet how to connect to that.

FAPI 2.0 and ISO 20022 built by the bank itself stay the goal. The gateway speaks the same, so a bank can replace it one day and Payzo doesn't notice.

**The gateway can do little in the core system.** Its user there may book only from accounts that people have linked, and only up to a daily limit. The bank sets both in the core system, not in the gateway. So whoever takes over a gateway doesn't have the bank.

## What a connection can do

Each connection lists what it can do, and the app offers only that.

| It can | If it can't, the person sees |
|---|---|
| Show the balance now | "Your bank doesn't show us your balance", and never an old number |
| Find the masked name for an account number | "We can't check whose account this is. Read the number once more." The limit for such a payment is lower |
| Say that money arrived at one of its banks: at once, in the daily report, or never. For that, our references have to travel with the money | "It has left your bank. The other bank is adding it" (`settled` in ADR 0005). Shops can link only a bank that says it at once |
| Move money at any hour | Before approving: when the money will move, or when to come back |
| Ask another bank to send money back | Staff ask outside the app. The person reads that it takes longer |
| Collect the shop fee | The shop gets a bill and pays it in the app |
| Let people sign in on the bank's page | The page asks for the account number, and then for a code that the bank sends to the number it knows. If it knows none, the app says what to ask for at the branch |
| Name the person with a reference that is the same at every bank | Nothing. We know of no connection that can (ABUSE-11) |

- **A code to a phone is enough to link an account, never to get back in.** At a bank without a sign-in, a forgotten PIN, a lost number or a freeze needs a visit to the branch. The branch approves it in the bank's system, and the gateway passes that on. Otherwise a SIM card alone would open an account.
- **What the bank charges, and who pays it,** is part of the connection, and the app shows it before the approval. The bank marks its fees as fees. Payzo compares the amount without them, so if the recipient's bank keeps its fee from the money, the whole amount still counts as arrived. A fee that isn't marked is a difference, and a case.
- **A bank may want its own confirmation.** Then the person confirms on the bank's page after approving in Payzo. Until then the payment is `checking`, with a button that leads there. Without a confirmation the bank refuses it.
- **Its times** are settings too (ADR 0005).

## Only with all seven rules

**A connection is used for payments only once it has shown all seven rules of ADR 0004,** in #59's checks or, where nobody can test it from outside, in writing from the bank. Our gateway keeps rules 2, 3, 4 and 6 by itself. It keeps rule 1 if the core system saves our reference together with the booking. Rules 5 and 7 depend on the core system.

**This is only a plan, and nobody builds it before a bank needs it:** how Payzo could work without a rule. No plan helps without rule 6.

| Without rule | Payzo would |
|---|---|
| 1 | Send once and never again. It saves that it sends before it does, and only one copy of the server can win. After a backup was put back, nothing from before it is sent |
| 2, 3 or 4 | Never end a payment because of "I don't know it". It stays `checking` and becomes a case |
| 5 | Ask for the status first, and for the lines after it |
| 7 | Book nothing by itself that comes back after an ending. Two staff members do it from the report |

## Banks that can't sign or publish a key

- **No signature.** Then only the encrypted connection protects an answer, and what we keep is our word and not the bank's (BANK-19).
- **No address for its public key.** Then the two sides hand over their keys in person. Each reads the fingerprint of its key (RFC 7638) from its own screen, and the other compares it. Two staff members put it into the settings. A stolen key counts until somebody calls the number that was agreed on that day, and two staff members take it out.

## Consequences

- We give a program to banks, so we have to keep it safe and up to date at each of them (#59).
- Where a connection is weaker than ADR 0004, the threat model says what that opens (BANK-13 to BANK-20).
