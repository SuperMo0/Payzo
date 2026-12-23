# Events go through CAP's outbox, and one worker tells people

**Unfinished (#39, part one).** The library is chosen and tried. Nothing below "The plan" is built yet.

## CAP, not Wolverine

Both were tried on 23 December 2026 with .NET 11, EF Core 11, PostgreSQL 18 and Kafka 4.4, signed in as `payzo_app`, which can't make tables.

| | CAP 10.1.1 | Wolverine 7.4.1 |
|---|---|---|
| Saved in the payment's transaction | Yes | Yes |
| Keeps sent events for 7 days | Yes, a setting (`SucceedMessageExpiredAfter`) | No, it deletes them. We would need a list of our own beside it |
| Paying while Kafka is off | **17 seconds** as it comes, 4 ms with `EnablePublishParallelSend` | 3 ms |
| Ignores an event that comes twice | No, that is ours to do | Yes |
| Tables | 2 | 11 |
| Kafka client | Confluent's, 310 million downloads | Dekaf, by one person, 316,000 downloads |

CAP keeps sent events by itself, so there is one list and not two. That decided it.

## What to know about CAP

Read in its source, except where it says tried:

- As it comes, a commit waits for Kafka (tried, see above). With parallel sending it waits only once 500 events for each processor are queued.
- A handler that ends with `OperationCanceledException` counts as **done**. A stopped worker or a slow provider would lose the message, so no such exception may leave a handler.
- It stores the text of a handler's exception with the event. So that text must never hold personal data.
- It makes its tables at every start, and only logs it when it can't. Ours come from a migration, and its `IStorageInitializer` is replaced **after** `AddCap`.
- One limit of tries counts for sending to Kafka and for handling. Sending must never give up, handling must.
- Its ids come from the network card. Two copies with the same one could collide, so each gets a random number instead.

## The plan

- **The servers only save events,** through CAP, and never talk to Kafka. The worker looks every second for new ones and publishes them. So Kafka can't slow down a payment.
- **An event says which payment and which step,** and nothing else. `events.published` takes the place of `payments.events`, which stays, unused, until the next release.
- **Whose payment it is** the worker learns through one more policy that shows the one payment whose id the transaction names. Then it opens a scope for each of the two people.
- **Each person hears of a step once:** a row for each person, payment and step is made together with its messages, and an event that finds one makes no new ones.
- **Push:** `Lib.Net.Http.WebPush` 3.3.1. The other library, `WebPush`, needs an old BouncyCastle that nobody maintains.
- **Email:** SMTP with MailKit, so that Mailpit takes it on a developer's computer and Resend in production (#57).
- **Kafka on a developer's computer:** `apache/kafka-native:4.4.0`, which started in 0.3 seconds and took 192 MB. The usual image took 3.5 seconds and 276 MB.
