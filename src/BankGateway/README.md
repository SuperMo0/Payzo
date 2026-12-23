# The gateway

A program that a bank runs beside its own system, so that its customers can use their accounts in apps they trust. The app is called a **partner** here. The gateway speaks open standards with it: OpenID Connect with the FAPI 2.0 Security Profile, certificates on both sides, and ISO 20022 messages in signed JWTs. The bank writes two small parts, and this page is all it needs for them.

```text
customer ──▶ the bank's own page ──▶ core system      notes a link to the chosen account
    │                                    ▲
    └──────▶ gateway: "I agree" ─────────┘            can use a link and end it, never make one
                  ▲
partner ──────────┘                                   asks through the gateway, with its certificate
```

## What the bank writes

**1. An adapter to the core system.** It is one class with seven methods, `ICoreSystem`. How it reaches the core system is up to the bank: a database, a web service, a queue.

| Method | What it does | What it must never do |
|---|---|---|
| `FindPersonAsync(link)` | Name, phone number, birthday if the bank shares it, account number | Find somebody without a link |
| `ReadBalanceAsync(link)` | What can be spent now | Read an account without a link |
| `FindNameAsync(account number)` | Whose account it is: the full name, or the part of it that the bank wants to show. It needs no link | Say anything else about the account |
| `BookAsync(order)` | Moves money once, to an account at this bank or another one, and stores the partner and its reference in the same step | Move it again for a reference of this partner that it knows, or after the time that the order names. Give an answer that isn't certain |
| `FindBookingAsync(partner, reference)` | What left or arrived at this bank for this partner with this reference, whether you know that it has arrived, and what has come back of it. Remembers it for at least 90 days, also after the link has ended | Say "nothing" when your system didn't answer. Say that it has arrived when you only know that it left |
| `ListDayAsync(day)` | Everything booked through the gateway that day, and each earlier payment of which something came back that day | Leave out what came back |
| `EndLinkAsync(link)` | Ends a link. Twice does no harm | Leave the account open to the gateway |

Amounts are decimals with two places, with their currency.

**Your system may be slow.** If it doesn't answer in time, throw. The order may stay in its queue: the gateway remembers that, sends it again if the partner does, and calls nothing refused before the time in the last order is over. What it needs from your system is only that it looks at that time right before it books. Give up on a call after some seconds, so that partners aren't left waiting.

**2. A page where the customer signs in and chooses an account.** It is an ordinary ASP.NET Core authentication scheme. When the gateway asks it to sign somebody in, it gets a `SignInRequest` with the bank and the phone number that the partner knows. When the customer has chosen an account, the page tells the core system to note a link under a random reference, and signs in with that reference in the claim `link`. A customer who doesn't want to, or can't, is signed in with the claim `declined` instead. The gateway then sends them back to the partner, which reads that they didn't agree.

The page notes the link before the customer reads what the partner will be able to do, and agrees. If they cancel there, the gateway ends the link. If they just close the page, nobody does, so the core system should forget links that are older than a year: that is how long an agreement counts.

The whole program is then as follows. Here the page is a part of it, which is good for trying things out. For real accounts, the page is a program of its own (below), and the scheme is one that asks another program, such as OpenID Connect.

```csharp
builder.AddBankGateway(signInScheme: "our-page");
builder.Services.AddKeyedScoped<ICoreSystem, OurCoreSystem>("our-bank");   // the bank's Id in the settings
builder.Services.AddAuthentication().AddCookie("our-page", …);

app.UseBankGateway();
```

Before the first start, after every new version and after changing a partner, run `MigrateBankGatewayAsync()`. It makes the tables, saves the partners, and makes the next key for the tokens when the newest is 90 days old. A key can be used for ten years, so nothing stops if you don't come to it. `src/TestBank` is a complete example with two pretend banks.

## Why the core system doesn't trust the gateway

The gateway can be reached from outside, so think of the day when somebody breaks into it. Three things keep the rest of the bank safe, and the gateway can't change any of them:

- **Only linked accounts.** Give the gateway a user of its own that sees nothing else. In the test bank, PostgreSQL does this with row-level security: `Core/Migrations` shows how.
- **A daily limit** for each account and for all together. `BookAsync` answers `OverLimit`. Let the database keep to it, by its own clock, so that it holds also against a gateway that somebody has changed. `Core/Migrations` in the test bank shows how. If you copy it, keep the line `update core.daily_limits set for_all = for_all`, although it changes nothing. Whoever books writes to that row first, so bookings at the same moment come one after the other. With `select … for update` instead, a gateway that runs its transactions in `repeatable read` would get around the limit: it waits too, and then still counts what was booked when it began. We tried both.
- **The bank's page runs apart from the gateway,** with a user of its own. Whoever takes over the one doesn't have the other. In the test bank both are one program for now, because its money isn't real.

## Paying, and asking how it stands

A partner orders a payment with the token of the person who pays. For asking afterwards it has a token of its own, which it gets with its certificate and which stands for no person, because a person can end the link at any time. That token opens nothing else, and only payments that this partner has sent.

The gateway writes down each order before it calls `BookAsync`. After that the books decide: what `FindBookingAsync` finds has left, if it is exactly the payment that was ordered. The partner hears `ACCC` if you know that the money is in the other account, and `ACSC` if you know only that it left. Often another bank tells you nothing more, and that is fine.

**When money comes back,** put it beside the payment, with a reference of its own for the line, the amount and the reason from ISO's list of return reasons. The partner gets that line with its own references on it, so it knows which payment came back. If all of it is back and it had never arrived, the gateway says `RJCT`. It remembers that, as it remembers `ACCC`: whichever of the two came first stays, also when your system has forgotten the payment.

**If nothing is in the books** a minute after the last message about the payment ran out, the gateway says "refused", for good. So your system must not book an order after its time. If it does, the gateway shows the line beside the refusal and writes an error into its log. What was in your books once stays paid for the gateway, also when your system has forgotten it after 90 days, and it never sends you that order again.

## Settings

In the section `Gateway`. If something is missing or wrong, the program doesn't start and says what.

| Setting | What it is |
|---|---|
| `Database` | A PostgreSQL database for the gateway alone |
| `PublicAddress` | Where customers come with their browser. Partners also know the gateway by it |
| `ServerAddress` | Where the partners' servers come, each with its certificate |
| `Banks` | `Id`, `Name` in Arabic (`Ar`) and English (`En`), and if you like a `Notice` for the top of every page. Several banks can share one gateway |
| `Partners` | `Id`, `Name`, `ReturnAddresses`, `KeysAddress` (where the partner publishes the keys that check its signatures) and `Certificates`: RSA, signed by themselves, for client authentication. The partner sends you all five, and never a private key |
| `Keys:Signing` | Certificates with their private keys, in PEM. The first one signs. Partners find the public half of each at `/.well-known/jwks` |
| `Keys:Encryption` | Certificates with their private RSA keys, in PEM. The first one locks the keys in the gateway's database. Those protect what only the gateway reads again, above all the tokens that partners keep for a year |
| `ClientCertificateHeader` | Only with a program in front (below) |

Make the keys on the gateway's server, and keep them there:

```sh
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -days 730 -subj "/CN=our bank, signing" -keyout - -out -
openssl req -x509 -newkey rsa:3072 -nodes -days 730 -subj "/CN=our bank, encryption" -keyout - -out -
```

**To change a signing key,** add the new one as the second for a day, so that partners have seen it. Then move it to the first place, and keep the old one behind it for a week. A stolen key you take out at once, and put a new one in its place. Partners read the new one within minutes, and refuse the old one after an hour at most. In both cases every link goes on, and a thief can't make tokens with this key.

**To change the key for encryption,** put the new one first and keep the old ones behind it for good, because older keys in the database need them. If none of them fits the database, the gateway doesn't start. Keep a copy of them, but not beside the copies of the database: without them every link ends, and customers have to link again. That is also what you want after somebody has stolen this key together with the database. Then replace it, delete the rows of `gateway.data_protection_keys`, and run `MigrateBankGatewayAsync()`.

## The two doors

Customers and partners' servers come in through different addresses. The second one lets nobody in without a certificate. A program in front, such as Caddy, checks it and passes it on in the header that you name in `ClientCertificateHeader`. It has to throw away such a header from outside, and nobody may reach the gateway around it. `deploy/test-bank/Caddyfile` does both.

## What it writes down

The gateway's database has the partners, what customers agreed to, the tokens it gave out, and the payments that partners ordered. Those stay for good, with both account numbers and the amount encrypted. It never holds a name. An answer, for example with a balance, stays for about ten minutes and encrypted, so that the same question gets the same answer when the first one got lost. What a partner asked for stays there for about a day, encrypted, and has the phone number in it. Its log says which partner ordered or asked about which payment, and has none of these either, as long as the category `OpenIddict` stays at `Warning`: below that, it writes down what partners ask.
