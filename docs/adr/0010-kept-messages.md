# What Payzo and banks say about a payment is kept, and no server can read it

If a bank says "we never got that order", or a customer says "you sent it twice", somebody has to show what was said. Both sides sign every message (ADR 0004). So Payzo keeps each one exactly as it was, with the public key that checked it. But they have account numbers in them, and those of a real bank can have names. So **the server locks each message for a key that no server has.** It can add one, and nobody who takes over the server or steals the database can read the old ones.

## What is kept

**Every signed message about a payment, in both directions:** orders, our questions, and the bank's answers to both. Also an answer that the bank has signed and that doesn't count, with a note that says why (`report`): it doesn't fit the payment (`DoesNotFit`), it makes no sense (`Unreadable`), it is too old or from the future (`WrongTime`), or it answers another question (`AnotherQuestion`). It ends nothing, but it is the bank's word. Otherwise a bank whose clock is wrong would leave no proof of anything that it said.

**An order that was approved with Face ID or a fingerprint** has what the phone signed in it, with the key that checks it (ADR 0004). This is the only place where that stays: beside the payment it is gone after some minutes, or after a day if somebody has changed the payment in the database. So it can still be shown years later that this person approved exactly this payment, also when they have turned Face ID off or closed their account.

**And every message that a bank sends by itself** (ADR 0004), with a note if it doesn't fit (`DoesNotFit`), makes no sense (`Unreadable`) or is about a payment that isn't ours (`UnknownPayment`). One with the wrong time isn't kept: it answers no question of ours, so somebody may have recorded it, and the bank hears that it has to sign it anew.

Not kept:

- **Anything about a balance,** which is shown and forgotten, and anything about linking an account. So an answer that calls itself something else than we asked for (`typ`) isn't kept, also if its signature is right: it could be one about a balance. ISO allows a balance in an answer about a payment too (`Bal` in `camt.052`), and Payzo would store it. That is why no connection may send one (ADR 0004).
- **What isn't signed as it should be, is for somebody else, or has no number.** That isn't the word of the bank to Payzo.

`banks.kept_messages` has one row for each message:

| Column | What is in it | The server may read it |
|---|---|---|
| `sender`, `number` | Who wrote it (`iss`), and the number they gave it (`jti`). Together they exist only once | Yes |
| `fingerprint` | Only for a message of a bank: a keyed hash (ADR 0002) of the kind, the text and the question that it answers. A message that is sent again gets a new signature and keeps its number, so this says whether it is the same one. Ours have none, because each has a new number, also when an order is sent again | Yes |
| `connection`, `kind`, `payment_id`, `kept_at` | Which way it went, what it is, about which payment we wrote or asked, or which one the bank named, and when. A payment that we don't know has no id | No |
| `report` | Why people have to look at it, as above | No |
| `checked_with` | The public key that fits the signature (RFC 7517) | No |
| `message` | The signed message, locked | No |

`payzo_app` can add rows and see three columns. Nobody can change or delete a row, also not the owner of the tables, unless they switch off a trigger.

## How it is locked

The signed JWT goes into an encrypted one (a nested JWT: RFC 7519, section 5.2, and RFC 7516). Microsoft's JWT library does it, which we have already. Any tool that knows these standards can open it: we tried `jose` for JavaScript, beside our own script.

- **RSA-OAEP with A256CBC-HS512.** We tried version 8.23 of the library: it can't lock with AES-GCM or with RSA-OAEP-256. A256CBC-HS512 also notices every change. RSA-OAEP uses SHA-1 inside. What is broken about SHA-1 is that somebody can make two texts with the same hash, and here that gains nobody anything. But NIST wants SHA-1 gone by the end of 2030, so look again when the library can do more. **It isn't safe from quantum computers:** whoever copies the locked messages today can open them once there is a computer that breaks RSA, which NIST deprecates after 2030 and disallows after 2035 ([IR 8547](https://csrc.nist.gov/pubs/ir/8547/final)), so real money needs another way to lock what has to stay secret for longer.
- **Not compressed.** That would save about 40%. RFC 8725 advises against it (section 3.6), because the length then says something about what is inside. It would also be one more thing that a tool has to know in ten years: `jose` took it out in version 5.0 and brought it back in 6.2.

## When a message can't be kept

| What | Then |
|---|---|
| **An order** | It isn't sent. It is kept after the decision to send it, and before it leaves. So money never moves without a trace. Payzo tries again while there is time, and after that the bank says that it never had it: `refused` |
| **A question** | It isn't asked |
| **The answer to a question** | It ends nothing, and no step follows from it. If it says that the bank knows the payment, Payzo notes that. Then it asks again |
| **The answer to an order** | The same. It ends nothing anyway, and Payzo notes that the bank has the order |
| **A message that a bank sends by itself** | The bank hears 503 and sends it again. Payzo asks how the payment stands all the same |

**The note matters more than the proof.** "I don't know it" ends a payment as `refused`, but never once the bank has shown that it has it (ADR 0005). If Payzo forgot that together with the message, a bank that loses its books could say that it never had the payment, although the money has left. The person would read "not sent" and pay again. So Payzo writes the note also if its server is just being stopped. In the code, `BankReply.KnowsIt` is that and nothing more, and there is no answer beside it that somebody could believe by mistake.

**An answer with the wrong time** is kept, and counts in the same way: if it names our own question, whose number is random, and fits the payment, the bank has the payment, whatever its clock says. "I don't know it" with the wrong time is worth nothing. It doesn't end the payment, and it doesn't show that the bank has it either.

What stays: if the database can't take the note either, Payzo has heard nothing until the bank says it again.

The log has an error each time, also if the database is only too slow. So nobody looks for the mistake at the bank. Payzo asks as often as usual meanwhile, and not more often. After 15 minutes people hear of such a payment, as of every other without an answer. If a bank uses the number of an old message for a new one, that one can't be kept either.

A kept order proves that Payzo wanted to send it, and not that it arrived. The bank's answer proves that. Keeping one takes a short transaction of its own, after the one that notes that the order goes out, so it holds no lock on the payment.

## The key

`Keys:BankArchive` is a certificate **without** its private key. The server doesn't start if the private key is in it, if it is that of another key of this server, or if it has fewer than 3,072 bits: shorter ones count only until the end of 2030 ([NIST SP 800-57](https://nvlpubs.nist.gov/nistpubs/SpecialPublications/NIST.SP.800-57pt1r5.pdf), table 4). Its last day means nothing, because nobody checks it.

- **Who has the private key.** During the test, the owner: made on a computer without internet, and kept in two places, never beside a copy of the database. It never gets into the cloud, because the owner's Google account would then open the database and the key together (CLOUD-5). With real money, one person must not be able to open messages alone. Whether two people each have a part, or a hardware module in Syria wants both, is decided with the other keys (ADR 0007).
- **Its passphrase** is long and random, and stands on paper, apart from the file. openssl makes a key from it with scrypt, which costs a guesser much memory for every try. What openssl does by itself (PBKDF2, 2,048 rounds) can be tried very fast. ADR 0002 has the commands.
- **A wrong certificate** in the setting loses every message from then on, and nothing else shows it. So the server says in its log at each start for which key it locks (`BankArchiveKey`), and `node scripts/open-bank-message.mjs archive.pem` says what a certificate or a key is called. Compare the two after every change.
- **Another key** goes into the setting, and new messages are locked for it from then on. Each message names its key by the fingerprint (RFC 7638). The old private key stays until the last of its messages is deleted, and is then destroyed. A new one every year means that a stolen one opens only a year.
- **A lost key:** what was locked for it can't be read any more, by anybody. Payments, the ledger and the audit log go on, because nothing in Payzo needs these messages. Of the orders, a bank with our gateway has a copy of its own (ADR 0004). Of its answers nobody has one.
- **A stolen key** opens everything that was locked for it, for whoever has the rows too. Change it at once. The server can't lock the old messages again, so only its holder could, on that computer.

## How staff open a message (#45, #48)

1. The dashboard shows which messages there are about a payment, when they came, and which of them has a report. For that, the staff's own role in the database gets the right to read the table. It still has no key.
2. A member of staff takes one out as a file and gives a reason. That goes into the audit log.
3. Whoever has the key opens it on a computer without internet, with [`scripts/open-bank-message.mjs`](../../scripts/open-bank-message.mjs). It is one file that needs only Node. It shows the text and the signed message as it came, and checks that the signature fits the key, that it is the message that the row says, and whether the key is the bank's (below). They give back what is needed, and no more.

This is slow on purpose. It is for a dispute with a bank, a court or the central bank. Nobody needs it to end a stuck payment: that is copied from a document of the bank (ADR 0005).

## How long, and how much

**A message is about two people, so it stays until the time is over for both.** With real money that is five years after the later one of them has left (`docs/spec.md`). During the test it is a fixed time that #61 sets. Messages about payments that we don't know have nobody to wait for, so for them their own age counts. #61 also makes the one exception from "nobody can delete": a role that can do this and nothing else, and finds them by `payment_id`. Copies in backups are gone 30 days later (ADR 0007). The table isn't split by month, because what is deleted together isn't from the same month.

**A payment that goes well leaves about 38 kB,** or 48 kB if both accounts are at the same bank, because each answer of that bank then has both accounts in it. We measured both in the demo on 28 December 2026. The order and the question right after it take 15 kB (17 kB), three messages that the banks send by themselves 9 kB, and the one more round of questions after them 15 kB (22 kB, ADR 0005). What a phone signed makes the order larger: 2.6 kB instead of 1.7 on its way to the bank, and 4.2 kB instead of 3.0 here. So a million payments a year are about 40 GB. One that stays open costs more. Asking both banks once leaves 15 kB, so every minute for a day is 21 MB. That is why a connection whose banks are slow by nature needs longer times in its settings (`AskThenEvery`). While a bank is silent only our questions are kept, up to 3 MB a day for each open payment.

**The most that a bank can leave.** Payzo reads at most 64 KiB of an answer (`LargestAnswer`). The usual one has 7 kB, one with ten lines of money that came back has 35 kB, and up to twenty lines have room. A full one takes 88 kB once it is locked. A bank that fills every answer and never lets a payment end is asked about 1,470 times on the first day. That is 130 MB for each payment, or 260 MB if the other bank does the same, and then up to 4 MB a day. Nobody but a bank can do this, because only what it has signed is kept. By itself it can send 600 messages a minute (`Banks:MostMessagesAMinute`), of 64 KiB at most: if somebody has its key, that is 78 GB a day. There is no limit for each payment: the message that is left out would be the one that somebody needs. → #56 for an alarm on the size of the table

## What it doesn't prove

- **An administrator of the database can add a false row.** Everybody may have the certificate, so everybody can lock something for it. But they can't sign as the bank. They would have to put a key of their own beside it, and its signature fits that key. So **whoever relies on a message gets the fingerprint of the bank's key from the bank itself,** or from what was agreed when it was connected, and gives it to the script. It compares, and says "the bank's key" or "NOT the bank's key". Without a fingerprint it says that nobody has checked whose key this is. And whatever stands in the message is printed so that it can't pass for the words of the script.
- **A bank can say that a key was never its own.** Its keys come from an address of the bank (ADR 0004), and only Payzo has written down what stood there on which day. Two things help. With the first message that a key has checked, its fingerprint goes into the audit log, whose checkpoints give it a date (#45 makes them). Both are saved in one transaction, so no message of a bank is kept without it. And the bank's own confirmation in writing is still missing (#59).
- **An administrator can also take a row away,** once they have switched off the trigger. An idea for #45: the audit record of each step gets a hash of the signed answer that led to it. Then the chain (ADR 0006) shows when an answer is missing, or isn't the one from that day.
- **Whoever takes over our server** can do more than an administrator of the database. They have the key that signs our messages, so they can make up one of Payzo's. They can add false rows with a key of their own and any time they like. They can add a row with the number of a bank's message before that one is kept, and then it can't be kept any more. And they can send an order without keeping it: "never without a trace" holds for an honest server only. What they can't do is sign as a bank, open an old message, or change or delete one. What shows it afterwards is outside of Payzo: the copy that a bank with our gateway has of each order, and the bank's report (#55).
- **Somebody can test a guess about a bank's message.** Whoever has the fingerprints and `Keys:Hashing` can write down what a bank may have said, and see whether the hash is the same. But the whole text has to be right, with each number and the moment that the bank wrote into it. So this confirms what somebody knows already, and hardly tells anything new. Our own messages have no fingerprint, so there is nothing to test.

## Considered

- **Encrypting them like names, with Data Protection** (ADR 0002). Then the server, and whoever takes it over, could read every message there ever was.
- **A private key in Google's key service.** The same Google account has the database.
- **CMS** (RFC 5652), which `openssl` opens without a script. What .NET has for it (`EnvelopedCms`) doesn't notice changes by itself, and it would be a second format beside JWT.
- **Files in a locked bucket,** like the checkpoints of ADR 0006. A stronger protection from deleting, but for a year nobody could delete a customer's data either.
- **`jose` in the script,** the library that most JavaScript programs use for this. It opens these messages too. But the script has to be read by whoever has the key, and to run on a computer without internet, so it is one file that needs only Node.

## Consequences

- **A new `Keys:Hashing`** makes all fingerprints useless, and the server can't work them out again. A bank that repeats a message from before the change is then told that its number is taken.
- **Nobody reads these messages by accident, and nobody notices by accident that a key is lost or was the wrong one.** So the drill of ADR 0007 opens the newest kept message too.
