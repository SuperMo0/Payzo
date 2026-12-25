# 18. A message that comes once

Ticket [#39](https://github.com/SuperMo0/Payzo/issues/39), its first part. Emails come next, and then the screens where you switch all this on.

## What it does

Somebody sends you 1,500 lira. Your phone is in your pocket, and Payzo isn't open. A second later the phone shows: "You got 1,500 lira. From Lama Haddad. The money is in your account."

And if a payment of yours comes back, because the other bank sent it back, you hear of that too. You needn't look.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Events` | The list of what happened, and the way through Kafka. |
| `src/Payzo.Server/Modules/Notifications/Phones` | Which phones get messages, and what we check about their addresses. |
| `src/Payzo.Server/Modules/Notifications/Telling` | Who is told what, and trying again. |
| `src/Payzo.Server/Modules/Notifications/Wording/Words.cs` | Every sentence, in Arabic and in English. |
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

**A key for each job.** The worker has its own user in the database. That user can read what a message needs, and that's all: no PINs, no phone numbers, no numbers of bank accounts. And it doesn't get the keys that Payzo uses with banks. So a thief in the worker can't pay. They could still read who sent whom how much, because that is what the messages say. A test has the whole list. If somebody gives the worker one right more, the test turns red, and they have to say why.

## How we know it works

- **The message is really opened.** The pretend Google of the tests doesn't just count what comes. It has the phone's secret key, opens the message as a phone would, and checks our signature. And so that we don't believe our own mistakes, a test first lets it open the example that stands in the official document.
- **Kafka stands still for real.** A test freezes a real Kafka and pays meanwhile. The payment goes through as always, because the server that takes it doesn't even know where Kafka is. Then Kafka wakes up, and the same worker brings the message.
- **Somebody who never stops talking.** The pretend Google says "no", begins to explain why, and never ends. Twelve times, because the worker has twelve hands. One more message still has to arrive. This test found a real mistake: the worker listened politely, for ever.
- **Everything is sent again.** A test sends all kept notes a second time, and looks that each phone has still got one message.
- **The thief's address.** Tests offer addresses inside our network, with another door, with a name that only looks like Google's. Nobody calls them.
- **Two people, one phone.** A test signs in a second person in the same browser, pays the first one, and looks that the phone stays silent.

## Try it

1. Start Payzo, and open <http://localhost:8025> in a second window. That's the inbox.
2. The screen to switch messages on comes later. Until then, `web/e2e/tests/notifications.spec.ts` does what it will do. Run `pnpm test:browser notifications` in `web/`, and look into the test: it prints nothing, but you can read every step.
3. Stop Kafka with `docker compose stop kafka`, and pay somebody. It works. Now look at `docker compose logs worker`: a few lines say that Kafka is away, and not a thousand.
4. Start it again with `docker compose start kafka`, and send everything of the last week once more: `docker compose run --rm worker events send-again`. Nobody gets anything twice.
