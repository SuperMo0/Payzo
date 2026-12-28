# 23. A message is a hint, and the answer is the truth

Ticket [#36](https://github.com/SuperMo0/Payzo/issues/36), third part. Until now only Payzo asked, and the bank answered. Now a bank can speak first.

## What it does

You pay somebody, and your bank is slow today. Payzo asks it every two seconds in the first minute, and then once a minute. The money arrives ten seconds after such a question. So you look at "checking" for fifty seconds more, for nothing.

Now the bank can say: "something happened to this payment". Payzo asks at once, and a moment later you read how it ended.

It also helps long after that. If money comes back days later, nobody would ask any more, because the payment has ended. The bank says so, and Payzo looks. Nobody is waiting then, so it takes a minute, and asks only once if the bank says three things.

This is only half of it: Payzo can listen, but no address leads to its door yet, and no test bank says anything. Both come next.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Banks/Messages/TakeBankMessage.cs` | The door. |
| `src/Payzo.Server/Modules/Banks/Connections/Gateway/GatewayConnection.Messages.cs` | Who may speak, and in which order that is checked. |
| `src/Payzo.Server/Modules/Banks/Connections/Gateway/NewsMessages.cs` | Which payment it is about, and whether everything fits. |
| `src/Payzo.Server/Modules/Payments/Carrying/ToldPayments.cs` | Wakes the payment. |
| `src/Payzo.Server/Modules/Payments/Carrying/PaymentCarrier.cs` | Asks. |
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

## Try it yourself

The tests need Docker. Run those of this page with `dotnet test --filter-class "*BankNews*"`, and look into `BankNewsTests.cs`.

- In `PaymentStore.Set`, let a turn always wipe `ToldAt` away. Which test notices?
- In `ToldPayments`, let a message about an unknown payment throw an error. What does the bank hear then?
- Why does Payzo ask only every two seconds, however many messages come? Who would suffer otherwise?
