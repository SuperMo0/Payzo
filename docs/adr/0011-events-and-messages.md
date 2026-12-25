# Events go through CAP's outbox, and one worker tells people

When money arrives, a phone shows it. That takes three steps, and each can fail without the others noticing: the payment is saved, Kafka carries the news, and Google or Apple bring it to the phone. This page says how nothing gets lost on the way, how nobody hears of something twice, and why none of it can hold up a payment.

## The way of an event

1. **The server saves it** in `events.published`, in the same transaction as the step of the payment (`Outbox`). So no event is lost, and none is about a payment that wasn't saved.
2. **The worker publishes it.** It looks every second for new ones and gives them to Kafka (`PublishEvents`).
3. **Kafka brings it to everybody who wants to know.** Today that is only the worker itself. It writes down in `events.received` that it has it, and only then tells Kafka so.
4. **The worker tells the two people,** each in a transaction for that person (`TellAboutPayments`, `Teller`).

**The servers never talk to Kafka** and don't know where it is. The worker is the same program with another setting (`RunsAs: Worker`) and its own user in the database. It gets no key for banks and nothing for signing in. It has no endpoints, takes care of no payments, and runs once. Two at the same time do no harm, as while a release goes out.

**An event says which payment and which step,** and nothing else. Whoever steals Kafka's disk learns that something happened to a payment, and nothing about anybody. Names and amounts come from the database when a message goes out. So an event can come late, twice or in any order: the worker asks how the payment stands now, and if it has gone on since, another event tells the person about that.

## CAP, and not Wolverine

The ticket left these two. Both were tried on 23 December 2026 with .NET 11, EF Core 11, PostgreSQL 18 and Kafka 4.4, signed in as `payzo_app`, which can't make tables.

| | CAP 10.1 | Wolverine 7.4 |
|---|---|---|
| Saved in the payment's transaction | Yes | Yes |
| Keeps sent events for 7 days | Yes, a setting | No, it deletes them. We would need a list of our own beside it |
| Paying while Kafka is off | **17 seconds** as it comes, 4 ms if events are only queued | 3 ms |
| Ignores an event that comes twice | No, that is ours to do | Yes |
| Tables | 2 | 11 |
| Kafka client | Confluent's, 310 million downloads | Dekaf, by one person, 316,000 downloads |

CAP keeps sent events by itself, so there is one list and not two. That decided it.

### What we changed about it

All of this is in `src/Payzo.Server/Events`, and each has a reason that we found in CAP's code or by trying it. **Look at it again with every new version of CAP.**

- **It publishes right after the commit,** in the program that saved the event, and whoever pays waits for Kafka. That is the 17 seconds. So our servers only save.
- **It has one limit for tries,** whether Kafka doesn't take an event or a person can't be told. The first must never end, and the second has to. So `PublishEvents` publishes without a limit, and CAP's own look for forgotten events finds none (`EventStorage`).
- **It takes a cancelled task for a finished one.** A worker that is just being stopped, or a provider that is too slow, would lose the message. `KeepErrorsShort` turns that into an error.
- **It stores the text of an exception with the event,** for weeks. The text of somebody else's exception can hold anything, so CAP gets one of ours that says nothing about a person. The real one is in the log, which masks personal data.
- **It makes its tables at every start,** and only logs it when it may not. Ours come from a migration.
- **It takes any 200 events that have to be tried again,** which can be the same ones each time. Then 200 messages that can't be sent would hold up all others. Ours come first that were tried least often. And one event that can't be read would stop the whole look. Ours is set aside.
- **It tries again one after the other,** and only the first time eight at once. That is quick enough: a round begins each minute, also if the last one isn't over, most of those that wait aren't due yet and take a few milliseconds, and once ten tries have shown that Google is down, its circuit breaker lets the others fail at once.
- **It can stop listening for good** after an error that isn't in its list, and only a line in the log says so. We read that in its code and told it to go on after all of them. We never saw it happen: with Kafka frozen, emptied or without the topic, and with a worker that stood still for five minutes, it also came back without this.
- **It takes the number that makes its ids unique from the network card.** Two copies of the server can have the same one, and then a payment could fail. So each copy gets a random one.

## Once, and not twice

Kafka promises to bring an event at least once, and we send kept events again on purpose. So the worker remembers whom it has told what: `notifications.notices` has one row for each person, payment and step, and the messages for that person's phones are made in the same transaction. Whoever finds the row makes no new messages. So an event that comes a week later says nothing to a phone that was added yesterday.

Before a message goes out, the worker takes it for 30 seconds, so that no other worker sends it at that moment. **What stays:** if the worker dies in the second between Google's answer and our note of it, the message goes out again. The phone then shows it once, because both have the same tag. Notices older than 60 days are deleted when the person is told something new. That is longer than any event is kept.

## When something stands still

| What | Then |
|---|---|
| **Kafka is down** | People pay as always. Events wait in the database, and the log says so once. When it is back, the same worker notices within about half a minute |
| **Kafka doesn't take one event** | It waits and is offered again each minute, the log names it, and the others go on |
| **An event can't be read** | It is set aside, as below, but until somebody has repaired it, however long that takes. The others go on |
| **Kafka lost what it had** | `docker compose run --rm worker events send-again` gives it all events of the last 7 days again (ADR 0007). Whoever was told isn't told again |
| **The worker is down** | The same as without Kafka. The next one goes on |
| **Google or Apple is slow or down** | Each try ends after 10 seconds. The message is tried again after about a minute, then after twice as long each time, up to an hour, or as long as they ask for within that hour. Each of them has a circuit breaker of its own. After a long outage it takes a while until all have heard: the worker looks at 200 events a minute |
| **They refuse a message for good** (413, for example), or this worker doesn't know the phone's key or service | After three tries the message is dropped, and the log says so. The phone stays, and gets the next one |
| **A message can't be sent for a day** | Its event is set aside: the log says so as critical, and the metric `payzo.events.set_aside` stays up until somebody has looked. `events set-aside` lists them, and `events try-again` tries them once more. After 30 days they are deleted |

`payzo.events.unpublished` and `payzo.events.oldest` say how many events wait for Kafka, and for how long, and `payzo.events.untold` how many are here but not everybody has been told. #56 sets alarms on all four. CAP itself would write an error into the log for each untold one, once a minute. That is switched off.

**Only the worker reports these numbers** (as `payzo-worker`). If it is dead, there are none, and nothing is red. So their absence needs an alarm too, and so does a worker that Kafka gives nothing to: Kafka knows how far it has read.

**Kafka is one small server** until real money, so it can lose what it already took. On a developer's computer it is `apache/kafka-native`, compiled ahead of time: it started in 0.3 seconds and took 192 MB, against 3.5 seconds and 276 MB for the usual image. Its makers offer it for development only, so staging and production get the usual one (#58).

## Notifications

They follow RFC 8030, 8291 and 8292, through `Lib.Net.Http.WebPush`. It uses .NET's own encryption. The more common `WebPush` for .NET needs `Portable.BouncyCastle`, whose last version is from 2021: BouncyCastle has gone on under another name since, and what is repaired there doesn't reach it. What is inside has the form of the W3C's [declarative push message](https://www.w3.org/TR/push-api/), which Safari shows by itself. For that, the address in it has to be whole (`https://…/activity/…`), because Safari reads it without a page.

- **The address comes from the browser,** and so from anybody who writes their own requests. Without a check our server would call whatever they say, also inside our network. So it has to be `https`, on the usual port, at one of four names or below: those of Google, Mozilla, Apple and Microsoft (`Push:Services`). The worker checks again before it sends, follows no redirect, waits 10 seconds at most, and throws away whatever comes below the status and the headers (`WithoutBody`): the library would read that to its end, and it may have none. A browser that isn't in the list gets a clear refusal, and the log names it.
- **A phone belongs to one person at a time.** A subscription belongs to the session in which it was made. The worker asks each time whether that session still counts. Signing out deletes the subscription. So does somebody else's signing in on the same phone, although the first one's session stays (ADR 0003). And because a browser has the same address for everybody who uses it, `notifications.phone_addresses` says which phone has it now: that of whoever switched notifications on last.
- **The address is a secret.** Whoever has it can recognise the phone elsewhere. In the database it is encrypted (ADR 0002), and it is in no log and no trace.
- **At most ten phones** of a person get notifications, the newest ones.
- **A phone that is gone** (404 or 410) is forgotten at once.
- **The app never switches notifications on by itself.** While they are on, it says at each start where they go now. If the server says that they are off here, it leaves them off.
- **On a locked screen others read along.** So a notification has the amount and the other person's full name, and never a balance, an account or the note, which somebody else wrote. It begins with "test money" while the money isn't real, where no phone cuts it off.
- **"You got it" is only for `completed`.** For `settled` it says that the money is on its way and their bank is adding it. If that goes back, both people hear of it.

**Our key** is `Keys:Push` (ADR 0002). A browser takes notifications only with the key that it was given when they were switched on. So a new key waits behind the old one for a release and then goes in front of it, and each app switches over the next time it opens.

## The change from `payments.events`

Until this release the servers wrote events into `payments.events`, and nobody read them. `events.published` takes its place. While the release goes out, servers from before it still run, and can take the last step of a payment. They write only into the old table. **People are told all the same:** a trigger passes on what is written there, in the same transaction. What stood there before was about payments that people know of long since, and isn't passed on. The next release drops the table and the trigger.

Old servers work with everything else as before: this release adds tables and rights, and changes none that they use. One thing they don't do: if somebody else signs in on a phone through an old server, the first person's notifications go on coming there until the new one switches theirs on, or until the first session ends.

**A new user in the database.** `migrate` stops with a clear message if `payzo_worker` isn't there. On a developer's computer that happens once, with a database from before.

## Considered

- **Letting the servers publish,** as CAP does by itself, with a queue in memory. It is as fast. But the queue has room for 500 events for each processor, and once it is full, whoever pays waits for Kafka again. Every copy would also need Kafka.
- **The customer's id in the event.** Then the worker wouldn't need its look at a payment (ADR 0001). But Kafka would know who pays whom, if only by numbers.
- **The same user in the database for the worker.** One user fewer, and a mistake in a server that answers the internet could ask whose payment any id is.
- **A queue of our own in PostgreSQL,** without Kafka. It would be enough for this ticket. The spec wants Kafka, because more will listen: the shop's screen (#52) and the monitoring.

## Consequences

- A new event is a record that is an `IEvent`, in the `Contracts` of its module, with nothing about a person in it. `Outbox.AddAsync` saves it.
- Whoever hears of events is told at least once, sometimes twice and late, and has to live with that.
- A notification comes one to two seconds after the step of the payment.
- CAP reads the clock itself, so tests can't move its times. They make them short.
