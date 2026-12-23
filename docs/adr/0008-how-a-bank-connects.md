# A bank connects in the way that is easiest for it

ADR 0004 says what Payzo and a bank speak. This page says how a bank gets there, and what people see where it can do less. In December 2026 we found no bank in Syria with a public interface for this, so a bank has to do as little as possible.

**A connection stands for one bank, or for a network with several.** Each linked account knows its bank, and the settings say which connection reaches it.

## Three ways

1. **Our gateway,** the way we expect most often. The bank runs this program on its own server, beside its core system. To Payzo it speaks everything in ADR 0004. Of the core system it needs seven simple things: find a person, read a balance, find a name, book, find a booking, list a day, end a link. The test bank is this gateway with a pretend core system.
2. **The bank's own interface,** if it has one. We adapt to it inside the connection.
3. **A network** that reaches several banks, such as the planned national one. Nothing public describes yet how to connect to that.

FAPI 2.0 and ISO 20022 built by the bank itself stay the goal. The gateway speaks the same, so a bank can replace it one day and Payzo doesn't notice.

**The gateway never makes a link.** The customer chooses the account on the bank's own page, which talks to the core system. The core system notes the link under a random reference, and the gateway gets only that. It can use a link and end it, but it can't make one, and it can't even name another account to pay from. A daily limit in the core system is the second line of defence: for each account and for all together, set by the bank and out of the gateway's reach. The test bank has both, and #59 checks a real one's. So whoever takes over a gateway doesn't have the bank.

This needs the page and the gateway to run apart from each other. In the test bank, PostgreSQL keeps the gateway's user to linked accounts, but the page and the gateway are one process.

## What a connection can do

Each connection lists what it can do, and the app offers only that. Where every test bank can do something, the right-hand column isn't built until a real bank needs it.

| It can | If it can't, the person sees |
|---|---|
| Show the balance now | "Your bank doesn't show us your balance", and never an old number |
| Find the name for an account number | "We can't check whose account this is. Read the number once more." The limit for such payments is lower (ADR 0005) |
| Say that money arrived at one of its banks: at once, in the daily report, or never. For that, our references have to travel with the money | "It has left your bank. The other bank is adding it" (`settled` in ADR 0005). Shops can link only a bank that says it at once |
| Move money at any hour | Before approving: when the money will move, or when to come back |
| Ask another bank to send money back | Staff ask outside the app. The person reads that it takes longer |
| Collect the shop fee | The shop gets a bill and pays it in the app |
| Let people sign in on the bank's page | The page asks for the account number, and then for a code that the bank sends to the number it knows. If it knows none, the app says what to ask for at the branch |
| Name the person with a reference that is the same at every bank | Nothing. We know of no connection that can (ABUSE-11) |

- **A connection says whether it counts as an approval** for a forgotten PIN, a lost number or a freeze. At a bank without a sign-in it doesn't, because a SIM card alone would then open an account. There, the person visits the branch. The branch approves it in the bank's system, and the gateway passes that on.
- **A bank may want its own confirmation.** Then the person confirms on the bank's page after approving in Payzo. Until then the payment is `checking`, with a button that leads there. Without a confirmation the bank refuses it.
- **Its times** are settings too (ADR 0005).

## Only with all seven rules

**A connection is used for payments only once it has shown all seven rules of ADR 0004,** in #59's checks or, where nobody can test it from outside, in writing from the bank. Our gateway keeps rules 2, 3, 4 and 6 by itself. It keeps rule 1 if the core system saves our reference together with the booking. Rules 5 and 7 depend on the core system.

**The settings of a connection say yes or no to each rule** (`KeepsRules`), and nothing is assumed: a missing one is a rule that nobody has seen. Without all seven, people can link an account there and see its balance, and that is all. Whoever wants to pay from it reads that Payzo can't do that yet with this bank. If it is the recipient's bank, the payer reads "not on Payzo yet", because where somebody has their account is nobody's business. And whoever has the account reads that they can't get money in it (ADR 0004). Payzo looks at both banks once more right before each instruction goes out. If one of them has lost a rule by then, nothing new goes out. An instruction that may have gone out before isn't sent again, and Payzo goes on asking about it. While the payer's bank is stopped, its "I don't know it" ends nothing, because it may be stopped for saying that about money that still moves. Once it is allowed again, that counts again.

**To stop a bank,** say no to one of its rules in any place that comes after the first one, such as `Banks__Gateways__0__KeepsRules__RemembersPayments=false`, and start the servers again. It stops all banks behind this connection. When a server starts, its log says for each connection whether payments can start and end there, which rules are missing, and which number it has in the settings: look there whether it has worked. The rules aren't a list, because .NET puts lists from several places together by position. A shorter one in a later place would take nothing away. A name that isn't a rule, a list, or a single word in place of the rules stops the server from starting. For the same reason it doesn't start with an empty list of connections or banks beside one that names some, or when two places give the connection at one position two names: the new one would have the rules of the old one. **Leaving a bank out of a later list doesn't stop it,** and nobody can notice that.

## Only a plan

Nobody builds this before a bank needs it.

**A bank that takes its fee out of a payment.** Today, a fee that shows up in the lines is a difference, and a case. Later the bank could mark it as its fee, and Payzo would leave it out of the comparison. But it may be at most what the app showed before the approval.

**A bank that can't keep a rule.** Without rule 6 there is no way. Without another one:

| Rule | Payzo would |
|---|---|
| 1 | Send once and never again. It saves that it sends before it does, and only one copy of the server can win |
| 2, 3 or 4 | Never end a payment because of "I don't know it". It stays `checking` and becomes a case |
| 5 | Ask for the status first, and for the lines after it |
| 7 | Book nothing by itself that comes back after an ending. Two staff members do it from the report |

**A bank that can't sign.** Then only the encrypted connection protects an answer, and what we keep is our word and not the bank's (BANK-19).

**A bank that can't publish its key at an address.** Then the two sides hand over their keys in person. Each reads the fingerprint of its key (RFC 7638) from its own screen, and the other compares it. Two staff members put it into the settings. A stolen key counts until somebody calls the number that was agreed on that day, and two staff members take it out.

## Consequences

- We give a program to banks, so we have to keep it safe and up to date at each of them (#59).
- Where a connection is weaker than ADR 0004, the threat model says what that opens (BANK-13 to BANK-20).
