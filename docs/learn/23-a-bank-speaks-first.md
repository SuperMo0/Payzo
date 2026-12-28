# 23. A message is a hint, and the answer is the truth

Ticket [#36](https://github.com/SuperMo0/Payzo/issues/36), third part. Until now only Payzo asked, and the bank answered. Now a bank can speak first, and the test banks do.

## What it does

You pay somebody, and your bank is slow today. Payzo asks it every two seconds in the first minute, and then once a minute. The money arrives five seconds after such a question. So you look at "checking" for almost a minute more, for nothing.

Now the bank can say: "something happened to this payment". Payzo asks at once, and a moment later you read how it ended.

It also helps long after that. If money comes back days later, nobody would ask any more, because the payment has ended. The bank says so, and Payzo looks. Nobody is waiting then, so it takes a minute, and asks only once if the bank says three things.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Banks/Messages/TakeBankMessage.cs` | The door. |
| `src/Payzo.Server/Modules/Banks/Connections/Gateway/GatewayConnection.Messages.cs` | Who may speak, and in which order that is checked. |
| `src/Payzo.Server/Modules/Banks/Connections/Gateway/NewsMessages.cs` | Which payment it is about, and whether everything fits. |
| `src/Payzo.Server/Modules/Payments/Carrying/ToldPayments.cs` | Wakes the payment. |
| `src/Payzo.Server/Modules/Payments/Carrying/PaymentCarrier.cs` | Asks. |
| `src/BankGateway/News/PaymentNews.cs` | On the bank's side: looks what has happened to a payment, and writes down what to say. |
| `src/BankGateway/News/NewsSender.cs` | Brings it to Payzo, again and again if it has to. |
| `src/TestBank/Controls/UnkindMessenger.cs` | Lets the test bank's messages come twice, mixed up, late or never. |
| `docs/adr/0004-bank-connection.md` | Why it is like this. |

## Ideas worth knowing

**A hint isn't a fact.** The message says "the money has arrived". Why doesn't Payzo just believe it? It is signed, after all.

Think of a friend who calls: "Your parcel is here!" You don't write "parcel received" into your books. You go to the door and look. If the friend was wrong, you walked a few steps for nothing. If you had believed them, your books would be wrong.

Messages come twice, late, or in the wrong order, and some never come. If each of them changed something, we would have to think about every order there is. But if a message only means "go and look", the order doesn't matter at all. Whoever looks sees how things stand *now*. A web service that calls you is often called a **webhook**, and this is the safest way to use one.

**But a hint can still tell you something.** Your friend is wrong about the parcel, perhaps. But how do they know that you have ordered one? Somebody must have told them.

It is the same with a payment. Sometimes a bank says: "I don't know this payment, I never had it." Usually Payzo believes that after a while, and you read "Not sent, no money left your account". Then you pay again. But what if one of the two banks had spoken about exactly this payment before? It can only know it because the payment did get there. So the first bank must have lost something, and perhaps your money has left. Payzo doesn't say "not sent" then. It goes on checking, and people look at it.

So a message never makes Payzo say something. It can only keep it from saying something that may be wrong. When you decide how much a hint may do, ask what happens if it is false. Here, a payment is checked for longer than necessary. The other way round, somebody would pay twice.

**How do you test every order?** You can't write them all down. So a program makes them up: up to eight messages, some false, some twice, at any moment, and a bank that starts late or hides something. Then it runs the same payment once more in silence, without a single message. Both have to end the same, with the same sums in the books.

**The message that came at the wrong moment.** Payzo has a note on each payment: "the bank said something". When Payzo has asked, it wipes the note away. Do you see the mistake?

1. The bank says something. Payzo writes the note, and asks.
2. While the answer is on its way, something *new* happens, and the bank says that too. The note is there already.
3. The answer comes. It is from before the new thing. Payzo wipes the note away.

Now nobody will ever ask about the new thing. So the note isn't "yes" or "no", but a **time**. Payzo remembers which time it saw when it began, and wipes the note away only if that time is still there. If there is another one, somebody has written meanwhile, and Payzo asks again.

**Everybody can knock.** The bank has no password here. Its signature on the message is the proof. So anybody on the internet could send something, and answering a stranger must cost us next to nothing. The door checks in this order: is there such a bank? Did you send much nonsense already? Is the signature right? Only then does it ask the database, write into the log or read what is inside. A guard looks at the pass before he opens the bag.

**Whose limit is it?** "At most 600 messages a minute for this bank" sounds safe. But who counts? If every message counted, a stranger could send 600 with a false signature, and the bank would hear "too many". So only signed ones count for the bank, and false ones count for the address they come from. Whenever you add a limit, ask who could use up somebody else's.

**How long do you wait for an answer?** To check a signature, Payzo sometimes asks the bank which keys it has. Everybody who comes meanwhile waits behind that question. There was a time limit, of course. But it ended when the answer *began*. Once the connection died in the middle of an answer, nobody ever got past that question again, long after the bank was well. So a time limit has to hold for all of the answer, and a test needs an answer that never ends.

**Say "thank you" to nonsense too.** What if the bank signs a message about a payment that we don't know? An error would be honest. But then the bank sends it again, and again. And somebody who wants to find out which payments exist would learn it from the difference. So the answer is always the same, and people look at the strange message later.

**Last things last.** Payzo first wakes the payment and then keeps the message. What if the power goes out in between? Then the bank never heard "thank you", so it sends the message again, and the payment is woken twice. That costs one question. In the other order, the message would be kept, the bank would be content, and nobody would ever ask.

## The bank's side

**Write it down before you say it.** The bank has moved the money, and now it wants to tell Payzo. What if Payzo is just being updated and doesn't answer? What if the power goes out right between the two?

You know this from a letter. If you only think "I have to write to my aunt", you may forget it. If the letter lies on the table by the door, you see it there every time you go out, until it is posted. Programs do the same: the message is first written into the database, into a table that is called an **outbox**. Another part of the program looks into the outbox every second, posts what is there, and takes it off the table only when the other side has said "got it".

**"Got it" can get lost too.** Payzo has the message and says so, and at this moment the bank's program stops. When it starts again, the message still lies on the table. Was it posted? Nobody can know. So the bank posts it again. A message that comes twice does no harm, but one that never comes does. That is why each message has a number: Payzo sees that it knows it already. Whenever something has to arrive, choose "perhaps twice" over "perhaps never", and make sure that twice doesn't matter.

**Where does the bank look?** The easy way would be: right after the money has moved, write the message down. But a bank can be slow. It says to Payzo "I have your order", and moves the money only a minute later, when nobody is waiting for the answer any more. Then no part of the program is there that could write anything down. So the gateway doesn't rely on that moment. It goes and looks what has become of each payment, every second at first and then less and less often. That finds everything: what was slow, what came back, and also what happened right before the power went out.

**Knock again, but politely.** If Payzo doesn't answer, the bank tries again after one second, then two, four, eight, and in the end once an hour. If it knocked every second for a whole day, it would only make things worse for somebody who has just fallen over. This is called **back-off**. And if Payzo says "come back in five minutes", the bank waits five minutes with *everything* that it has for Payzo. Otherwise a hundred messages would each knock once, just to hear the same. After a whole day, thousands of letters may lie on the table. Then the fresh ones go first, because somebody is waiting for them, and the old ones follow a few at a time.

**Somebody else's queue.** Two copies of the gateway look into the same outbox, so that one can fall over. How do they not post the same letter twice? Whoever takes one writes "back in 30 seconds" on it, in the same step in which they find it. The other copy sees that and leaves it alone. If the first one falls over, the 30 seconds pass, and the other one takes it.

## Try it yourself

The tests need Docker. Run those of this page with `dotnet test --filter-class "*BankNews*"`, and those of the bank's side with `--filter-class "*NewsTests"` and `--filter-class "*BankSpeaks*"`.

- In `PaymentStore.Set`, let a turn always wipe `ToldAt` away. Which test notices?
- In `ToldPayments`, let a message about an unknown payment throw an error. What does the bank hear then?
- In `NewsSender`, give a message a new number for every try. Which test notices, and what would Payzo do?
- Start everything with `docker compose up --build --wait`, link an account and pay. Then look what the bank has said: `docker compose exec postgres psql -U postgres test_bank_gateway -c "select topic, kind, noted_at, tries from gateway.news"`.
- Why does Payzo ask only every two seconds, however many messages come? Who would suffer otherwise?
