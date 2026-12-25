# 18. A message that comes once

Ticket [#39](https://github.com/SuperMo0/Payzo/issues/39), its first part. [Page 19](19-receipts-by-email.md) is about emails.

## What it does

Somebody sends you 1,500 lira. Your phone is in your pocket, and Payzo isn't open. A second later the phone shows: "You got 1,500 lira. From Lama Haddad. The money is in your account."

And if a payment of yours comes back, because the other bank sent it back, you hear of that too. You needn't look.

You switch this on in Me, under "Notifications and receipts", or on Home, where Payzo offers it once you have linked an account.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Events` | The list of what happened, and the way through Kafka. |
| `src/Payzo.Server/Modules/Notifications/Phones` | Which phones get messages, and what we check about their addresses. |
| `src/Payzo.Server/Modules/Notifications/Telling` | Who is told what, and trying again. |
| `src/Payzo.Server/Modules/Notifications/Wording/Words.cs` | Every sentence, in Arabic and in English. |
| `web/apps/payzo/src/shared/notifications` | Switching them on and off on a phone. |
| `web/apps/payzo/src/service-worker/messages.ts` | What wakes up when a message arrives, and shows it. |
| `tests/Payzo.Server.Tests/Notifications` | What has to be true. `PretendPushService` plays Google and Apple there. |
| `docs/adr/0011-events-and-messages.md` | Why it is like this. |

On your own computer nothing goes to a real phone. What would, waits at <http://localhost:8025>.

## Ideas worth knowing

**Don't do it while somebody waits.** When a payment arrives, we could call Google at once, and then go on. But Google may be slow, and then paying is slow. Google may be down, and then what? Is the payment wrong because a message didn't go out? Of course not. So the server does only its own work, and leaves a note: "payment 123 is completed". Somebody else reads the notes and does the rest. That is the **worker**: the same program, started a second time with another job.

**The note and the payment are one thing.** Where does the server leave the note? If it saves the payment first and then writes the note, it may stop between the two, and nobody is told. If it writes the note first, the payment may fail, and we tell people of money that isn't there. So both go into the same database in one **transaction**: either both are there, or none. This list of notes has a name, the **outbox**, like the tray on a desk where the letters wait for the postman.

**What is Kafka for?** The worker takes the notes and gives them to Kafka, a program that does one thing: it takes messages and hands them to everybody who asked for that kind. Today only one is listening. Later the screen in a shop wants to know too that a customer has paid. Then nobody has to change the payments. The shop just listens as well.

**Nobody can promise "exactly once".** This is the most interesting part. The worker sends you a message, and before it can note "sent", the power goes. When it is back, did you get it? It can't know. It can send it again, and perhaps you get it twice. Or it doesn't, and perhaps you never get it. There is no third way, in no system in the world. So one chooses "at least once", and makes sure that twice does no harm. We do that at two places:

- **Before anything goes out,** the worker writes down "told Huda that payment 123 arrived". The database allows this line only once. If the same note comes again, from Kafka or because we sent the notes of a whole week again, the line is there already, and nothing happens.
- **On your phone,** both messages have the same name. If the second one comes after all, it takes the place of the first one, and you see one.

**Late is not wrong.** A note says only *which* payment, and not "tell Huda that she got 1,500". Before the worker writes the message, it looks up how the payment stands now. Suppose Kafka was down for an hour and the money has gone back since. Then nobody hears "you got it".

**A note that says little can't give much away.** Kafka keeps the notes on its disk. If somebody steals that disk, they read "payment 123 is completed", and not who, not how much, not to whom.

**Try again, but not like a child.** If Google doesn't answer, we ask again after a minute, then after two, then four, up to an hour. If a thousand of us asked every second, a service that has just got up would fall over again. If Google says "I will never take this", we ask twice more and then leave it. In all other cases we stop after a day, and put the note aside in a place where a person looks. Throwing it away in silence would be the worst: then nobody would ever know that something is broken.

**Somebody gives you an address. Do you go there?** Your browser tells us where its messages should go, such as `https://fcm.googleapis.com/…`. But whoever writes their own requests can say anything: "send mine to `http://10.0.0.5/delete-everything`". That is an address inside our own network. Nobody outside can reach it, but our server can, and it would knock at that door for them. This trick is called **SSRF**, and big companies have fallen for it. So we have a short list, Google, Mozilla, Apple and Microsoft, and go nowhere else. And if one of them says "please go over there instead", we don't.

**Whose phone is it?** You lend your sister your phone, and she signs in to Payzo with her own number. Now a payment for you arrives. The browser is the same, so its address is too. If we thought only of addresses, she would read who pays you. So an address belongs to one person at a time, and to one signing in. When that ends, the messages end.

**A locked screen isn't private.** The phone lies on the table, and everybody around it can read. So a message has the amount and the name, because without them it would be useless. It never has what is left in your account, or your account number, or the note that somebody wrote.

**You can ask only once.** Before a website may show you anything, your browser asks: "Allow notifications?" You know that question from sites that ask in the first second, before you have read a word. You say no, of course. And a browser remembers a no for good: the site can't ask again, and you would have to look for a switch deep in the settings. So Payzo explains first, in its own words, what you would get. That question costs nothing: put it away, and nothing is lost. Only when you tap does the real one come. Some phones even insist on this. An iPhone asks only in the very moment of a tap, and only in an app that is on the home screen.

**Two have to say yes.** Your browser knows whether you have allowed it. Our server knows whether you have switched it on. What if one says yes and the other no? Then it is half on, and that is the worst: the app says "on", and you wait for a message that never comes. So the switch shows "on" only if both say so. If the second one says no, or doesn't answer, the first one takes its yes back. And if you switch it off, nothing in the app ever switches it on again, however often it starts. Sometimes it ends without you: after three months you sign in again, or your browser gets itself a new address. The app doesn't switch it on by itself then either. It asks you again on Home, and you decide.

**The page is closed, and still something happens.** How can a website show you anything while it isn't open? A small part of it stays behind on your phone, and sleeps: the **service worker**. When a message arrives, the browser wakes it up for a moment. It shows the message and sleeps again. It has to show *something* each time. Otherwise a site could wake your phone all day long without your knowing, and so browsers take the permission away from one that stays silent.

**Where does a tap lead?** To the address that stands in the message. Do we just go there? Think of the address that a browser gave us above: never trust one that somebody hands you. The app opens only the page of a payment, and nothing else, even if the message asks for it. And if the app is locked, your PIN comes first.

**A key for each job.** The worker has its own user in the database. That user can read what a message needs, and that's all: no PINs, no phone numbers, no numbers of bank accounts. And it doesn't get the keys that Payzo uses with banks. So a thief in the worker can't pay. They could still read who sent whom how much, because that is what the messages say. A test has the whole list. If somebody gives the worker one right more, the test turns red, and they have to say why.

## How we know it works

- **The message is really opened.** The pretend Google of the tests doesn't just count what comes. It has the phone's secret key, opens the message as a phone would, and checks our signature. And so that we don't believe our own mistakes, a test first lets it open the example that stands in the official document.
- **Kafka stands still for real.** A test freezes a real Kafka and pays meanwhile. The payment goes through as always, because the server that takes it doesn't even know where Kafka is. Then Kafka wakes up, and the same worker brings the message.
- **Somebody who never stops talking.** The pretend Google says "no", begins to explain why, and never ends. Twelve times, because the worker has twelve hands. One more message still has to arrive. This test found a real mistake: the worker listened politely, for ever.
- **Everything is sent again.** A test sends all kept notes a second time, and looks that each phone has still got one message.
- **The thief's address.** Tests offer addresses inside our network, with another door, with a name that only looks like Google's. Nobody calls them.
- **A phone that isn't one.** No test has a real iPhone, or a person who taps "Allow". In the tests, Chrome itself decides whether notifications are allowed, wakes the service worker up and shows what it gets. Three things are played: the person who answers, the address that only Google can give, and the finger on the notification. So somebody still has to try it on a real phone, before many people use it.
- **Two windows.** You switch it on in one window, and open a second one in that very moment. The second one asks the server, hears "off", and wants to tidy up. A test does exactly this, and looks that they are still on afterwards. The windows take turns, like people at a counter.
- **Two people, one phone.** A test signs in a second person in the same browser, pays the first one, and looks that the phone stays silent. Another one looks at the phone itself: a message with a name in it lies there, its owner signs out, and hands the phone to somebody. We had forgotten this one at first. Nothing new came, but the old message was still there to read.

## Try it

1. Start Payzo, and open <http://localhost:8025> in a second window. That's the inbox.
2. Open Me, then "Notifications and receipts", and switch them on. Your browser asks you now. On your own computer the message itself lands in the inbox, and not on your screen. Then say no for once: click the sign next to the address, and block notifications. Look what the page says, without loading it again.
3. Stop Kafka with `docker compose stop kafka`, and pay somebody. It works. Now look at `docker compose logs worker`: a few lines say that Kafka is away, and not a thousand.
4. Start it again with `docker compose start kafka`, and send everything of the last week once more: `docker compose run --rm worker events send-again`. Nobody gets anything twice.
