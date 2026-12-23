# 15. Every way a payment can end

Ticket [#36](https://github.com/SuperMo0/Payzo/issues/36). This page is about its first part: a bank that behaves badly. [Page 17](17-kept-messages.md) is about the second, how Payzo keeps what banks say. The third, where banks send messages by themselves, comes next.

## What it does

Most payments take a second. This ticket is about the others. The bank says no. The other bank can't take the money, and it comes back. The bank needs three minutes, or says nothing at all. Each time, the person should read what really happened to their money, and why.

Ticket #34 already had most of the rules for that. But our test bank was always kind, so we could only pretend: a test took the bank's answer and rewrote it. Now the test bank can really be difficult, and Payzo has to cope with it.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/TestBank/Controls` | The switches that make the test bank difficult, and the web server that they have to themselves. |
| `src/TestBank/Core` | The pretend bank's books. Money that comes back has a table of its own there. |
| `src/BankGateway/Messages` | What the bank says about a payment: is it there, has it only left, is it back? |
| `src/Payzo.Server/Modules/Banks/Connections/PaymentRule.cs` | The seven promises of a bank. Without all of them, nobody pays there. |
| `tests/Payzo.Server.Tests/Payments/EndingTests.cs` | Every ending, one test after the other. A good place to start reading. |

## What the switches do

| Tell the payer's account | What the person reads |
| --- | --- |
| Refuse | Not sent, and why |
| Send it back after 90 seconds | It has left your bank. Then: returned, because the account there can't be used |
| Wait for three minutes | Sending, then checking with the banks, then sent |
| Fall silent | Checking with the banks, until the bank speaks again |
| Never say that it arrived | It has left your bank, and nobody knows more |

## Ideas worth knowing

**Break it yourself, before others do.** A fire drill isn't there because somebody hopes for a fire. Banks will be slow, silent and confused one day, and that day is a bad moment to find out what our app does then. So we build the trouble ourselves and look. Large companies even switch off their own servers on purpose, on an ordinary morning. It is called **chaos engineering**.

**A switch like that is dangerous.** Whoever reaches it can make a stranger's payment fail. The easy way would have been one more address on the bank's web server, with a rule: "only if the request came in through port 8081". But how does the server know the port? One common way is to read it from the request (the `Host` header), and a request says whatever its sender writes. That is like a guard who asks "are you allowed in here?" and believes the answer. So the switches have a web server of their own. The usual one doesn't refuse them. It has never heard of them. **What isn't there can't be opened.**

**Several locks, because one can be forgotten.** The switches are off unless a setting turns them on. The program in front doesn't pass that port on. The port isn't published. And if somebody turns them on where real people sign up, the bank refuses to start and says why. Any one of these would do. But people make mistakes in settings, and two mistakes at once are rare. This is **defence in depth**.

**No big red button.** You can say "be slow with *this account*". You can't say "be slow". If you could, one person trying something out would stop everybody else's payments, and all would look for a mistake that isn't there. When you build something dangerous, make it impossible to use it on everybody by accident.

**The money left. That is all we know.** Jasmine Bank sends 750 lira to Cloud Bank. Does Jasmine know that they arrived? Often not. It gave them away, and nobody called back. It's like a letter: the post office knows that it left. So the bank now says one of two things: "it is in the other account" or "it has left us". Payzo shows two different texts for them, because "sent" would be a promise that nobody can keep.

**Money doesn't disappear on the way back.** The account at Cloud Bank is closed. So the 750 leave Jasmine, find no home, and return. In the books that isn't "cancelled". Nobody takes an eraser. There are two lines: 750 out, 750 in. The second has a number of its own and says why. That is how Payzo can tell you "it came back because the account there is closed", and not just "something went wrong".

**"No" can be about something else.** Payzo hears nothing, so it says once more: "please pay Huda 750". The bank answers "refused". Is it? No! The bank means: "you have said that already". It refuses the *second letter*, and the first one was paid long ago. If we now tell you "not sent", you pay again, and Huda has 1,500. So we look at the reason behind each no. Seven reasons mean "that was a repeat", and they end nothing.

**Read the original.** Banks around the world share one list of such reasons, from ISO. When we wrote our rules we couldn't open it, and used a copy that somebody had made. Now we have compared each code with the real list. Almost all was right. But one code that we took for a clear "no" means that an authority has blocked the money, so it may be stuck, and people have to look. And two others mean "you have reached your bank's limit", which is good to know, and we had only said "refused". **A copy is fine to start with. Before you rely on it, look at the original.**

**Trust has to be shown.** We rely on seven promises of each bank, such as "if you say it twice, I pay once". What if a bank keeps only six? Then a payment there could go wrong in a way that nobody can repair. So the settings list each promise that a bank has shown. One missing, and nobody pays there. We don't write "all fine" by default and hope that somebody corrects it. What nobody has written down counts as no.

**Each bank has its own patience.** One bank answers in two seconds, another in twenty. If Payzo waited the same for all, it would worry people at the slow one, or bore them at the fast one. So the times belong to the bank, and a test pays at two banks with different times and looks at the clock.

## How we know it works

- **With a real bank, or almost.** Nearly every test here uses the test bank as it runs, with its books. After each payment we count the money in both accounts, by the bank's own books and not by ours.
- **From outside.** One test starts the whole system and knocks at every door to get to the switches: the one for people, the bank's own port, Payzo's side. First it checks that they work from inside. Otherwise it would also be happy if they were simply broken.
- **After a restart.** One server stops while a payment is open. Another one starts, knows nothing but the database, and finishes the job.

## Try it yourself

Start the system, sign up, link a bank, and find your account at the test bank. The switches answer only inside the bank's own network, so you ask from there:

```sh
docker compose exec test-bank wget -qO- 'http://test-bank-gateway:8081/accounts?phone=%2B963944123456'
```

- Put your bank and your account number into this, and pay somebody. What do you read, and when?

  ```sh
  docker compose exec test-bank wget -qO- --header 'Content-Type: application/json' \
    --post-data '{"givesBack":{"afterSeconds":20}}' http://test-bank-gateway:8081/accounts/jasmine/YOUR-NUMBER
  ```

- Try `{"waitsSeconds":30}`. Then try `{"waitsSeconds":400}`. Why does the second one end differently? (Page 12 has the answer: a letter says until when it counts.)
- Send `{}` to make the bank kind again.
- Try to open `http://test-bank.localhost:8090/accounts` in your browser. Then look into `compose.yaml` and find three reasons why it can't work.
- Take one of the seven rules out of `KeepsRules` in `src/Payzo.Server/appsettings.Development.json`, build again, and try to pay.
