# What Payzo and banks say about a payment is kept, and no server can read it

If a bank says "we never got that order", or a customer says "you sent it twice", somebody has to show what was said. Both sides sign every message (ADR 0004). So Payzo keeps each one exactly as it was, with the public key that checked it. But they have account numbers in them, and those of a real bank can have names. So **the server locks each message for a key that no server has.** It can add one, and nobody who takes over the server or steals the database can read the old ones.

## What is kept

**Every signed message about a payment, in both directions:** orders, our questions, and the bank's answers to both. Also an answer that doesn't fit the payment or makes no sense, with a note that says so (`report`).

Not kept: anything about a balance, which is shown and forgotten, and anything about linking an account. And what isn't signed as it should be, or answers another question. That isn't the word of the bank, and it ends nothing (ADR 0004).

`banks.kept_messages` has one row for each message:

| Column | What is in it | The server can read it |
|---|---|---|
| `sender`, `number` | Who wrote it (`iss`), and the number they gave it (`jti`). Together they exist only once | Yes |
| `fingerprint` | A keyed hash (ADR 0002) of the kind, the text and the question that it answers. A message that is sent again gets a new signature and keeps its number, so this says whether it is the same one | Yes |
| `connection`, `kind`, `payment_id`, `kept_at` | Which way it went, what it is, about which payment, and when. A payment that we don't know has no id | No |
| `report` | Why people have to look at it: `DoesNotFit` or `Unreadable` | No |
| `checked_with` | The public key that fits the signature (RFC 7517) | No |
| `message` | The signed message, locked | No |

"Can read" means the right in the database. `payzo_app` can add rows and see three columns. Nobody can change or delete a row, also not the owner of the tables, unless they switch off a trigger.

## How it is locked

The signed JWT goes into an encrypted one (a nested JWT: RFC 7519, section 5.2, and RFC 7516). Microsoft's JWT library does it, which we have already. Any tool that knows these standards can open it: we tried `jose` for JavaScript, beside our own script.

- **RSA-OAEP with A256CBC-HS512.** We tried version 8.23 of the library: it can't lock with AES-GCM or with RSA-OAEP-256. A256CBC-HS512 also notices every change. RSA-OAEP uses SHA-1 inside. What is broken about SHA-1 is that somebody can make two texts with the same hash, and here that gains nobody anything. But NIST wants SHA-1 gone by the end of 2030, so look again when the library can do more.
- **Not compressed.** That would save 29% for an order. RFC 8725 advises against it (section 3.6), because the length then says something about what is inside. It would also be one more thing that a tool has to know in ten years: `jose` took it out in version 5.0 and brought it back in 6.2.

## When a message can't be kept

| What | Then |
|---|---|
| **An order** | It isn't sent. It is kept after the decision to send it, and before it leaves. So money never moves without a trace. Payzo tries again while there is time, and after that the bank says that it never had it: `refused` |
| **A question** | It isn't asked |
| **The answer to a question** | It counts for nothing, as if it had never come. So the payment doesn't end, and Payzo asks again |
| **The answer to an order** | It ends nothing anyway. Payzo notes that the bank has the order and goes on. Forgetting that would be dangerous: a bank that loses its books could then say that it never had the payment (ADR 0005) |

Each time there is an error in the log. After 15 minutes people hear of such a payment, like of every other without an answer. If a bank uses the number of an old message for a new one, that one can't be kept either, and counts for nothing.

An order in the table says that Payzo wanted to send it, and not that it arrived. The bank's answer says that. Keeping one takes a short transaction of its own, after the one that notes that the order goes out. So nobody waits for it who wants to do something else with the payment.

## The key

`Keys:BankArchive` is a certificate **without** its private key. The server doesn't start if the private key is in it, if it is that of another key of this server, or if it has fewer than 3,072 bits: shorter ones count only until the end of 2030 ([NIST SP 800-57](https://nvlpubs.nist.gov/nistpubs/SpecialPublications/NIST.SP.800-57pt1r5.pdf), table 4). Its last day means nothing, because nobody checks it.

- **Who has the private key.** During the test, the owner: made on a computer without internet, with a passphrase, and kept in two places, never beside a copy of the database. It never gets into the cloud, because the owner's Google account would then open the database and the key together (CLOUD-5). With real money, one person must not be able to open messages alone. Whether two people each have a part, or a hardware module in Syria wants both, is decided with the other keys (ADR 0007).
- **Another key** goes into the setting, and new messages are locked for it from then on. Each message names its key by the fingerprint (RFC 7638). The old private key stays until the last of its messages is deleted, and is then destroyed. A new one every year means that a stolen one opens only a year.
- **A lost key:** what was locked for it can't be read any more, by anybody. Payments, the ledger and the audit log go on, because nothing in Payzo needs these messages. The bank has its own copy.
- **A stolen key** opens everything that was locked for it, for whoever has the rows too. Change it at once. The server can't lock the old messages again, so only its holder could, on that computer.

## How staff open a message (#45, #48)

1. The dashboard shows which messages there are about a payment, when they came, and which of them has a report. For that, the staff's own role in the database gets the right to read the table. It still has no key.
2. A member of staff takes one out as a file and gives a reason. That goes into the audit log.
3. Whoever has the key opens it on a computer without internet, with [`scripts/open-bank-message.mjs`](../../scripts/open-bank-message.mjs). It is one file that needs only Node. It shows the text and the signed message as it came, and checks that the signature fits the key and that it is the message that the row says. They give back what is needed, and no more.

This is slow on purpose. It is for a dispute with a bank, a court or the central bank. Nobody needs it to end a stuck payment: that is copied from a document of the bank (ADR 0005).

## How long, and how much

**A message is about two people, so it stays until the time is over for both.** With real money that is five years after the later one of them has left (`docs/spec.md`). During the test it is a fixed time that #61 sets. Messages about payments that we don't know have nobody to wait for, so for them their own age counts. #61 also makes the one exception from "nobody can delete": a role that can do this and nothing else, and finds them by `payment_id`. Copies in backups are gone 30 days later (ADR 0007). The table isn't split by month, because what is deleted together isn't from the same month.

**A payment that goes well leaves about 14 kB,** or 21 kB if both banks are asked: a million of them a year are 14 to 21 GB. One that stays open costs more, about 7 kB for each question with its answer. Asked every minute for a day at both banks, that is 20 MB. So a connection whose banks are slow by nature gets longer times in its settings (`AskThenEvery`), and an outage of a bank for a day fills more than a good month.

## What it doesn't prove

- **An administrator of the database can add a false row.** Everybody may have the certificate, so everybody can lock something for it. But they can't sign as the bank. They would have to put a key of their own beside it, and the script would say that it fits. So it prints the fingerprint of the key, and **whoever relies on a message compares that with the bank's:** from the bank itself, or from what was agreed when it was connected.
- **They can also take a row away,** once they have switched off the trigger. An idea for #45: the audit record of each step gets a hash of the signed answer that led to it. Then the chain (ADR 0006) shows when an answer is missing, or isn't the one from that day.
- **Whoever takes over our server** has the key that signs our messages. So they can make up a message of Payzo's, and never one of a bank.

## Considered

- **Encrypting them like names, with Data Protection** (ADR 0002). Then the server, and whoever takes it over, could read every message there ever was.
- **A private key in Google's key service.** The same Google account has the database.
- **CMS** (RFC 5652), which `openssl` opens without a script. What .NET has for it (`EnvelopedCms`) doesn't notice changes by itself, and it would be a second format beside JWT.
- **Files in a locked bucket,** like the checkpoints of ADR 0006. A stronger protection from deleting, but for a year nobody could delete a customer's data either.

## Consequences

- **A new `Keys:Hashing`** makes all fingerprints useless, and the server can't work them out again. A bank that repeats a message from before the change is then told that its number is taken.
- **Nobody reads these messages by accident, and nobody notices by accident that a key is lost.** So the drill of ADR 0007 opens one kept message too.
