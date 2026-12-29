# Events go through CAP's outbox, and one worker tells people

When money arrives, a phone shows it. That takes three steps, and each can fail without the others noticing: the payment is saved, Kafka carries the news, and Google or Apple bring it to the phone. This page says how nothing gets lost on the way, how nobody hears of something twice, and why none of it can hold up a payment.

## The way of an event

1. **The server saves it** in `events.published`, in the same transaction as the step of the payment (`Outbox`). So no event is lost, and none is about a payment that wasn't saved.
2. **The worker publishes it.** It looks every second for new ones and gives them to Kafka (`PublishEvents`).
3. **Kafka brings it to everybody who wants to know.** Today that is only the worker itself. It writes down in `events.received` that it has it, and only then tells Kafka so.
4. **The worker tells the two people,** each in a transaction for that person (`TellAboutPayments`): on their phones (`Teller`), and by email if they want that (`Receipts`).

**The servers never talk to Kafka** and don't know where it is. The worker is the same program with another setting (`RunsAs: Worker`) and its own user in the database. It gets no key for banks and nothing for signing in. It has no endpoints, takes care of no payments, and runs once. Two at the same time do no harm, as while a release goes out. `migrate` stops with a clear message if the database has no such user, which happens once on a developer's computer with a database from before.

**An event about a payment says which one and which step,** and nothing else. Whoever steals Kafka's disk learns that something happened to a payment, and nothing about anybody. Names and amounts come from the database when a message goes out. So an event can come late, twice or in any order: the worker asks how the payment stands now, and if it has gone on since, another event tells the person about that.

**Money that goes back after `completed` has an event of its own,** `payments.money-back`, because the payment stays `completed` (ADR 0005), and its state says nothing new. It can go back in several parts, on different days, and each is news. So each part has a row in `payments.money_back`, one for each of the two people, made when their half is booked, and at most ten for a payment (ADR 0005). The event names the payment and that row, and nothing else. A row never changes, so an event about it is true however late it comes. If the worker was away for a day and a payment arrived and went back meanwhile, nobody hears any more that all of it is there. The message about the part says all of it: how much, out of how much, and from or to whom. It never says to the payer who sent the money back, because only their own bank has spoken by then.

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
- **It tries again one after the other,** and only the first time twelve at once. That is quick enough: a round begins each minute, also if the last one isn't over, most of those that wait aren't due yet and take a few milliseconds, and once ten tries have shown that Google is down, its circuit breaker lets the others fail at once.
- **It can stop listening for good** after an error that isn't in its list, and only a line in the log says so. We read that in its code and told it to go on after all of them. We never saw it happen: with Kafka frozen, emptied or without the topic, and with a worker that stood still for five minutes, it also came back without this.
- **It takes the number that makes its ids unique from the network card.** Two copies of the server can have the same one, and then a payment could fail. So each copy gets a random one.

## Once, and not twice

Kafka promises to bring an event at least once, and we send kept events again on purpose. So the worker remembers whom it has told what: `notifications.notices` has one row for each person, payment and step (or for the part that went back), and the messages for that person's phones are made in the same transaction. Whoever finds the row makes no new messages. So an event that comes a week later says nothing to a phone that was added yesterday.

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
- **A phone belongs to one person at a time.** A subscription belongs to the session in which it was made. The worker asks each time whether that session still counts. Signing out deletes the subscription. So does somebody else's signing in on the same phone, although the first one's session stays (ADR 0003). The app then also takes away what the phone still shows, because each message has a name and an amount in it. It does the same when it hears that the server has ended the session. And because a browser has the same address for everybody who uses it, `notifications.phone_addresses` says which phone has it now: that of whoever switched notifications on last.
- **The address is a secret.** Whoever has it can recognise the phone elsewhere. In the database it is encrypted (ADR 0002), and it is in no log and no trace.
- **At most ten phones** of a person get notifications, the newest ones.
- **A phone that is gone** (404 or 410) is forgotten at once. That also happens to somebody who still wants them: a browser can give up its address at any time, and if a message goes out before the app is opened again, they are off here from then on. The same is true after signing in again, at the latest after 90 days, because a subscription belongs to its session. The app can't tell either from a switch that somebody turned off elsewhere, so it leaves them off, and Home offers them again.
- **The app never switches notifications on by itself,** and asks only after a tap: on the switch in Me, or on an offer that Home makes once there is an account. A browser asks once, and whoever says no has to find its settings. While notifications are on, the app says at each start where they go now, also if the browser has lost the address meanwhile. If the server says that they are off here, it leaves them off, and the browser forgets its address. If the server says nothing, nothing changes. The offer on Home stays until somebody puts it away, says no, or switches them off.
- **On an iPhone they exist only in the app on the home screen,** so in its browser the app shows how to add it instead of a switch.
- **A tap on one leads to the page of a payment** and nowhere else, whatever stands in the message. Safari opens the address by itself, and there only what we encrypt decides.
- **A message that the app can't read** still shows a sentence, in both languages. Browsers take the permission away from an app that is woken up and shows nothing.
- **On a locked screen others read along.** So a notification has the amount and the other person's full name, and never a balance, an account or the note, which somebody else wrote. It begins with "test money" while the money isn't real, where no phone cuts it off.
- **What goes back after `completed`** is told like a payment that comes back: to the payer under "money comes back", and to the recipient under "money arrives". Each part has a tag and a topic of its own, so it takes the place neither of "you got it" nor of another part.
- **"You got it" is only for `completed`.** For `settled` it says that the money is on its way and their bank is adding it. If that goes back, both people hear of it. The one who was waiting reads that it went back to the sender, and never that it didn't arrive: it can have been there for a moment (ADR 0005).

**Our key** is `Keys:Push` (ADR 0002). A browser takes notifications only with the key that it was given when they were switched on. So a new key waits behind the old one for a release and then goes in front of it, and each app switches over the next time it opens.

## How an open app hears of it

Notifications are for an app that is closed. In an open one, the person sees money arrive in the app itself: on Home the payment lands in the list and the balance changes, and on every other screen a small message comes down from the top. Home has it too for a payment that isn't in its list. That one shows the last five by when they were made, so money that comes back days later isn't among them, and without an account here there is no list at all.

**The app asks.** `GET /arrivals` gives the last five payments that came, are on their way or went back, whatever changed last first. The app asks every 5 seconds on Home and every 15 elsewhere (`arrivals.ts`), but only while it is in front, unlocked and has a connection. So on a phone that nobody uses it ends after five minutes.

- **What is news** the app decides. The first answer after opening or unlocking is where it starts: what is in it was there before. After that, each payment is news once for each state, so money on its way and the same money once it is there are two pieces of news. Neither the server nor the phone remembers any of this. Money can come in the moment after Home has asked for its list and before this first answer. The app sees it by the server's times, `changedAt`, and asks for list and balance once more, without a message. If the last change is about an older payment that isn't among the five on Home, it does that at each start. That costs one more round of questions, and never more.
- **What goes back after `completed`** is a list of its own in the same answer, `back`: the last five parts, each with its id, by which the app knows whether it is news. The app makes one list of both (`news.ts`) and tells a part like any other news, with how much it was and out of how much. Two parts of one payment are two pieces of news. A payment on its own page isn't said: the page changes, also behind an open receipt. If its answer gets lost, the message says it after all. And an open page of money that has arrived asks again every 30 seconds, so neither it nor a receipt goes on saying "it's there". How a payment stood when somebody looked at its page before is forgotten as soon as there is news of it. If "you got it" still waits, or stands on the screen, when a part of the same payment goes back, the part takes its place. Such a payment isn't in `arrivals` any more. An app from before this list knows a payment by its id and its state, and `completed` means "you got it" there. So it would say that once more when money goes back, also to the payer.
- **It doesn't count as using the app,** so the lock after five minutes comes as before. If a question gets lost, as on a slow line, or only our gateway answers, as for a moment while the servers start again, the app asks again as usual, and after three in a row once a minute. It does that at once if our server has an error, or waits as long as `Retry-After` says. After a 401, 403 or 404 it stops.
- **The message waits** while somebody types a PIN, answers a question or is about to pay, and while nobody sees the app. Then it comes, or on Home the row in the list. If the app locks first, it says nothing.
- **The balance** is asked for once more, on average at most every 10 seconds, however many payments come. For money that comes that is the main account. Money that came back is in the one that paid, and money that left again was in the one that had got it. The answer doesn't say which, so the app asks for each that Home shows. If the bank says nothing, the old number stays, and isn't called the one from now. An answer to an older question never takes the place of a newer one. The app never adds anything up.

### A notification while the app is in front

It would say the same as the app, on top of it, also over the name of the person whom somebody is paying. So the service worker first asks the window in front. If that promises to say it itself, the phone shows nothing. The app looks at once then, so this is also the quickest way for it to hear of money.

- **Only in Chromium,** which we recognise by `navigator.userAgentData`. Browsers want to see a notification for each message, and otherwise count it against us. Chromium makes an exception while a window of ours can be seen ([its source](https://chromium.googlesource.com/chromium/src/+/main/chrome/browser/push_messaging/push_messaging_notification_manager.cc), read on 25 December 2026). Firefox has none, and Safari shows our messages by itself. There both appear.
- **Both name a piece of news in the same way,** with the tag of its notification: `payment-…`, or `back-…` for a part that went back. The app promises only a tag that it finds in the server's answer. One that it doesn't find or doesn't know is left to the phone. Only a "you got it" that comes after a part of that payment has gone back is shown by neither: it isn't true any more, and the part is news of its own.
- **No news gets lost without a word.** If no answer comes within three seconds, the phone shows the notification. The app only promises it if it is still in front once it has heard of the payment. The promise is kept when the row lights up on Home, the payment's own page has changed or the message is there, and not before. If the app locks first, somebody leaves it or closes it, or its own message doesn't load, it gives the notification back, and the phone shows it after all.
- **What stays:** if the phone itself ends the app in the moment in which a message waits there, nobody gives it back. The payment is in the list the next time. The same holds if somebody signs in, signs out or unlocks the app in another window: this one can't know then whether it is still the same person, and saying nothing is right.

### What the asking costs

Measured on 25 December 2026 in the stack of a developer's computer, with four processors for everything:

| | |
|---|---|
| One question | About 0.7 kB: the answer takes 0.4 kB (1 kB before it is compressed), and the question with what goes around both about as much again, which is worked out and not measured |
| An hour on Home, without a pause | 720 questions, about 0.5 MB. Elsewhere 240, and 0.2 MB |
| 1,000 open apps | 200 questions a second if all of them are on Home, and 67 if none is |
| 200 questions a second | Both servers together were busy with it for less than one processor, and PostgreSQL for a quarter of one. Half of the answers came within 5 ms, and 99 of 100 within 22 ms |

PostgreSQL finds the five in an index that has only such payments, also for somebody with very many (`ArrivalTests`). There are no traces of these questions, or they would be more than all others together. The metrics count them.

**Look at this again** when more than about 5,000 apps are open at the same moment, or when five seconds are too long, as at the till of a shop (#51). Then the server has to tell the app, over server-sent events or a WebSocket. Both keep a connection open for each app, need something between the copies of the server, such as Redis, so that the right one hears of a payment, and have to end by themselves when the app locks. For now that would be much more to build and to look after, for a few seconds.

## Receipts by email

Whoever wants to can add an email address, and gets a receipt there when a payment of theirs is `completed`: the one who paid and the one who got it, each in their language. One more email goes out when money that somebody sent came back, and says why. For `settled` there is none, because a receipt says what is done.

**If money goes back after `completed`, the receipt isn't the whole truth any more.** So whoever got one gets another email for each part, with how much, out of how much, when, and for the payer why. The payer gets it also without a receipt, as for a payment that comes back. A recipient without a receipt gets none. After 60 days Payzo has forgotten whom it told what, and so who has a receipt. Then only the payer gets an email, and the recipient hears of it on the phone.

**Alerts by email,** for example about a new phone, would fit in here later. The first one to build is "Your receipts now go somewhere else", to the address before and to the phones (#43): today nobody is told that (WEB-23).

A receipt says which way the money went, how much, the other person's full name, when (in Syrian time), the payment's number and where to find it in the app. It never has a balance, an account or the note. Its subject and its text say "test money" while the money isn't real.

### Who does what

1. **The server takes the address,** with the PIN or Face ID, as for the account where money arrives. Otherwise whoever holds somebody's open phone for a minute could have all receipts sent to themselves. It saves the address in `new_emails`, and in the same transaction the event `notifications.email-code-wanted`. That one names the customer and the code by their ids, and never the address. So Kafka's disk says that some customer adds an address, and nothing about payments of theirs.
2. **The worker makes the code when it sends it,** and keeps only its keyed hash. So nothing that waits anywhere has the code in it, and no server gets the password for sending.
3. **The person types the code,** and the server moves the address to `emails`. Until then, the address that was confirmed before stays in use. The code has six digits, lasts 10 minutes and allows 5 tries. It proves that somebody reads this mailbox, and nothing else: it signs nobody in and proves no phone number (ASVS 6.3.6).
4. **The worker sends receipts** when it hears of a payment's step, by the same event as for phones and after these. It looks up the address right before it sends, so nothing goes to one that was taken away a moment ago.

Switching receipts off and taking an address away need no PIN. A new address that still waits for its code can be taken away alone, and the one in use stays.

| Table | What is in it | The servers can | The worker can |
|---|---|---|---|
| `notifications.emails` | The confirmed address of each person who has one, whether they want receipts, and when it was refused for good | Read, add, change, delete | Read, and change `refused_at` |
| `notifications.new_emails` | An address that nobody has confirmed yet, with the id, the state, the hash, the end and the tries of its code | Read, add, change, delete | Read, change `state`, `code_hash` and `code_ends_at`, and delete those older than a day, of all customers, without seeing them |
| `notifications.notices` | As for phones. `about_id` is the payment, the part of it that went back, or the code, and `channel` says whether it is for the phones or for the email | Nothing | As for phones |
| `notifications.messages` | As for phones. An email has no `phone_id` | Nothing | As for phones |

Both addresses are encrypted for their customer (ADR 0002), and both tables show each customer only their own row (ADR 0001). **Nothing in the database says that two people have the same address,** and nothing in Redis, where the limits are counted. A family can share one, and nobody is told.

### It must not become a way to write to strangers

| Limit | Value | Who counts it |
|---|---|---|
| Codes that a person can ask for | 5 a day, 3 a day for one address, one a minute | The server, and it says so |
| Codes that go to an address, whoever asks | 3 a day | The worker, right before it sends |
| Receipts for a person | 30 a day | The worker |
| All emails of Payzo | 100 a day, of which the last 20 are only for codes | The worker |

All but the one for a minute are settings (`Email`). A day is one of the clock in UTC, which ends at three at night in Damascus.

- **What others have asked for the same address** nobody is told. When an address has got its three codes, the worker makes one more, keeps its hash and says `sent`, and only the email isn't sent. So a wrong code gets the same answers as always. And because it takes less time to send nothing, the app hears `onItsWay` for the first ten seconds, whatever happens. If all emails of the day are used up, everybody hears that the code couldn't be sent, whichever address it is. The app has to say, to everybody who waits for a code: "Nothing there? Look among unwanted mail, or try again tomorrow."
- **What stays of that:** while the provider is down or takes longer than ten seconds, a code that goes out is `onItsWay` for longer, and one that doesn't isn't. Whoever tries another address at the same moment can see the difference. And somebody can ask for a stranger's address three times, and then its owner can't confirm it on that day.
- **What stands behind a plus sign** counts as the same mailbox, and so do capital letters. **What stays:** Gmail also ignores dots, and others don't, so we count each way to place them as a mailbox of its own. One person can send 5 codes a day to somebody at Gmail, and several people more, up to the 100 of the day.
- **Only what may have arrived counts for an address or a person.** A refusal doesn't. An email whose answer got lost does, because it is most likely there.
- **100 a day,** because a provider's free plan often ends there. **Raise it before inviting many people** (`Email:MostADay`). The last ones are kept for codes, because without a code nobody can add an address. When a day's are used up, the rest is dropped and doesn't wait: on the next day it would take the place of the new ones. The payments are in the app all the same. The log says it once a day, as critical, and `payzo.emails.paused` counts each one. A person who got their 30 is no news for anybody.
- **The email with the code** says that somebody has typed this address into Payzo, and that whoever didn't can ignore it. It names nobody.
- **Nothing that somebody has typed stands in a subject or a header,** except for the address itself in `To`. MimeKit reads that and writes the headers. The HTML part escapes everything.
- **An address is what MimeKit reads as exactly one mailbox,** with nothing around it, at most 254 letters, and at a name on the internet: no `localhost` and no number of a computer. We have one rule of our own about what stands before the @: no quotes (`"some body"@mail.example`), only the plain form that RFC 5322 calls a dot-atom. RFC 5321 (4.1.2) says that nobody should have an address that needs them, and many providers refuse them. With them, everybody's address could be written in endless ways, each with three codes a day of its own. A domain in other letters, such as `مثال.com`, is taken and kept in the form that every mail server knows (`xn--…`, RFC 5890), unless invisible signs are in it. Before the @ only ASCII works, because the other letters need SMTPUTF8 (RFC 6531) on every server on the way, and many don't have it. Such an address is refused at once, instead of losing its emails later.

### How it is sent

With MailKit over SMTP, for a real provider and for the inbox of a developer's computer alike. Only the address, the user, the password and the sender differ (`Email:Server`). The connection is encrypted and the certificate checked: with TLS from the start (`smtps://`, port 465, which RFC 8314 prefers) or with STARTTLS (`smtp://`), and never without. Only the developer's inbox may do without. Outside of `Development` the worker doesn't start with that setting, nor without a password. MailKit also asks whoever signed the certificate whether it was withdrawn, so the worker has to reach their address too (#58).

| What | Then |
|---|---|
| **The provider is down, silent, slow or says "not now"** (4xx), or it doesn't let us in | One try ends after 20 seconds. It is tried again like a notification: after about a minute, then after twice as long each time. Once half of the tries of the last two minutes have failed, and there were at least three, nobody asks for a minute. At most four emails are on their way at once, and the worker has twelve hands, so eight are always left for phones |
| **An answer that never ends** | The same 20 seconds, and at most 64 KB of it are read. MailKit alone kept 500 MB of one within three seconds |
| **A receipt can't be sent for a day** | Its event is set aside, as for phones |
| **A code can't be sent for 10 minutes** | It is given up, and the app says so. Nobody waits for it any more |
| **"Never" for this message** (5xx) | After three tries it is dropped, and the log says so |
| **"Never", because of the mailbox itself** (5.1.1, 5.1.2, 5.1.3, 5.1.6, 5.1.10 or 5.2.1 of RFC 3463) | Nothing goes there any more, from the first time on. The app says that the address takes no mail, until the person confirms it again or takes another one. Any other refusal says nothing about the address: if our own account at the provider has trouble, it refuses everybody, and nobody should have to type a code again because of that |
| **The provider takes it, and the mailbox refuses it later** | We don't hear of it. Only the provider's own reports would say so (#58) |
| **The provider has all of it, and the answer gets lost** | It most likely goes on from there, and nobody knows. So this last answer gets 30 seconds of its own. RFC 5321 (4.5.3.2.6) allows ten minutes, but for so long one worker can't hold on to a message. If none comes, the email counts as sent and goes out again. After three tries in all it is dropped. A receipt has the same `Message-ID` each time, and many mailboxes then show it once. An email with a code has another one each time, and only the newest code counts, which the email says |
| **The worker dies between the provider's answer and our note** | The email goes out again, in the same way |

An email that can't be sent holds up no notification, and the other way round. Both use the same event, the same notices and the same tries (`Messages`). The counter `payzo.notifications.messages` says which of the two it was (`channel`).

**An address that nobody confirms** is deleted a day after the last code was asked for. The worker looks when it starts, and then every hour. **An address that the person takes away** is gone at once.

## Considered

- **Switching notifications on by itself** once somebody has allowed them in the browser's settings, as Chrome advises. The switch would then move without a finger on it.
- **Sending the address again when the browser changes it** (`pushsubscriptionchange`). After five minutes the server refuses everything until somebody unlocks the app, so that would only work in the first ones. The next start does it, if no message went to the old address before that (see "A phone that is gone").
- **Letting the servers publish,** as CAP does by itself, with a queue in memory. It is as fast. But the queue has room for 500 events for each processor, and once it is full, whoever pays waits for Kafka again. Every copy would also need Kafka.
- **The customer's id in the event.** Then the worker wouldn't need its look at a payment (ADR 0001). But Kafka would know who pays whom, if only by numbers.
- **The same user in the database for the worker.** One user fewer, and a mistake in a server that answers the internet could ask whose payment any id is.
- **A library of the email provider** instead of SMTP. Another provider would then need other code, and the developer's inbox a third one.
- **The code in the event,** or made by the server. Then it would stand in the database and in Kafka for days.
- **The new address and its code in Redis,** as for signing in. They would go away by themselves. But the address and the event that needs it couldn't be saved together, and Redis knows no rows that only one customer sees.
- **A Kafka group of its own for emails.** CAP gives all groups the same hands, so a silent provider would hold up phones all the same.
- **A queue of our own in PostgreSQL,** without Kafka. It would be enough for this ticket. The spec wants Kafka, because more will listen: the shop's screen (#52) and the monitoring.

- **Server-sent events or a WebSocket for open apps,** now. See "What the asking costs".
- **Asking less often while nothing comes.** Most money comes while nobody is waiting for it, and then the first one would be late.
- **Remembering on the phone what was told,** so that money that came while the app was locked is news too. Nothing personal stays on the phone, and it is in the list.

## Consequences

- A new event is a record that is an `IEvent`, in the `Contracts` of its module, with nothing about a person in it. `Outbox.AddAsync` saves it.
- Whoever hears of events is told at least once, sometimes twice and late, and has to live with that.
- A notification comes one to two seconds after the step of the payment.
- CAP reads the clock itself, so tests can't move its times. They make them short.
