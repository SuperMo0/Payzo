# 11. Several accounts, and where your money arrives

Ticket [#33](https://github.com/SuperMo0/Payzo/issues/33)

## What it does

You can link more than one bank account, at one bank or at several. Home shows each with its own balance. In **Me** you open an account, choose **Receive money here**, or remove it. Both need your PIN or your face.

Money that people send you always arrives in exactly one of your accounts. If you remove that one, Payzo first asks which other one takes its place. And whoever sends you money sees the name that stands with that account.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Banks/Linking/LinkedAccounts.cs` | Linking, choosing where money arrives, removing. |
| `src/Payzo.Server/Modules/Banks/Contracts/LinkedAccountsTurn.cs` | The turn that every change waits for, also for other modules. |
| `src/Payzo.Server/Modules/Banks/Linking/UnusedPermissions.cs` | Giving a permission back to the bank, now or later. |
| `src/Payzo.Server/Modules/Banks/Migrations/…_AddReceivingAccounts.cs` | The rules that the database itself keeps. |
| `web/apps/payzo/src/features/banks/account-screen.tsx` | The screen of one account. |

## Ideas worth knowing

**Exactly one.** "One of my accounts receives money" sounds easy: put a tick beside one of them. But then the program has to be careful everywhere. If it ticks the new one and stops before it unticks the old one, there are two. The other way round, there is none, and money for you has nowhere to go. So we don't use ticks. There is a second table with one line for each person, and that line names an account. A line can name only one account, so two are impossible.

**Two locks that need each other.** And none? The database can check that something exists before you point at it. That is a **foreign key**. We use two of them, in both directions. The line has to point at an account that is really there and really yours. And whoever has an account has to have a line. So you can't take away the account that receives money, and you can't take away the line. Even if our program has a mistake one day, the database says no.

There is a riddle in it: the line needs the account, and the account needs the line, so which comes first? The database lets us answer: check the second rule only when everything is written, at the end of the transaction.

**Exactly one, but of no use.** What if a bank stops working with Payzo, and your money was to arrive there? The rule still holds: there is one line, and it names that account. But nobody can pay into it. The database can't know that. So the app looks: if money arrives in none of the accounts that you see, it says so, and shows how to choose another. And if you link a new account just then, Payzo takes that one, because there is nothing to lose. A rule in the database keeps the data in order. It doesn't promise that the data is useful.

**Whose name?** Picture a couple who gave one phone number to two banks. He signs up and links his account. Later he adds the account at the other bank, which is hers. If Payzo kept one name for the whole person, everybody would read *his* name, also when the money goes to *her* account. A name is only true together with the account that it came from. So each account keeps its own, and it changes together with where the money goes. When you store something, ask: what is this a fact *about*?

**One after the other.** Imagine two phones of yours, at the same moment. One removes account A and says "receive at B". The other removes B and says "receive at A". Each is fine alone. Together they would leave you with nothing. So whoever wants to change your accounts first waits for a turn, like at a counter with one clerk. The second one then sees what the first one did, and hears "there is no account A any more". Other people have counters of their own, so nobody waits for you.

A payment needs that turn too. It is written down by another part of the server, and while that happens, nobody may remove the account that pays. There is a trap here. The server has only a few connections to the database. If a payment holds one and then waits for a second one, and ten others do the same, all of them wait for ever. So the payment takes its turn over the connection that it has already.

**Why ask for the PIN?** Removing an account takes no money. But picture your phone, unlocked, on a table. Somebody could choose the account that you share with your brother, and your next salary lands there. So the rule is: whatever changes where money goes needs a fresh yes from you. That yes counts for exactly what you saw. If your phone asked "receive money at Jasmine Bank?", the answer is worth nothing for another account.

**Ask only about what is there.** Before your face can approve something, the server makes up a riddle for your phone and remembers it for five minutes. At first it did so for any account number that somebody named, also for one that doesn't exist. A stranger with an account of their own could have asked a million times, and filled the memory. Now the server first looks whether the account is yours. Whatever you store because somebody asked, make sure that they can't ask without end.

**Taking the key back.** When you linked the account, your bank gave Payzo a key for it. Forgetting the key isn't enough, because it would still open the door. So Payzo tells the bank: "this key is over". That is an old and simple standard, RFC 7009. From then on, a copy of the key that somebody stole opens nothing.

**When nobody is at home.** And if the bank doesn't answer just then? We could say "try again later". But you want Payzo out of your account *now*. So for you the account is gone at once. Payzo puts the key into an envelope for later, and tries again: after a minute or two, then after two, after four, and in the end once an hour. In the same step in which the account goes, the envelope is written. So it can't happen that the account is gone and the key is forgotten. This is a small version of an **outbox**: first write down what you still have to tell somebody, together with what you did. Then tell them, as often as it takes.

There are more keys that nobody uses. If you link the same account again, the bank gives a new key, and the old one is over. If Payzo refuses a link, for example because the bank knows you by another number, the bank has given a key all the same. And the server can stop just after it got one. So a new key goes into an envelope *first*, and the step that links your account takes it out again. Then it doesn't matter what goes wrong in between. When something must not be forgotten, write it down before you begin, and not when you notice that it failed.

On the envelope stands only the bank. Nobody needs to know whose account it was, so we don't write it down. That is harder than it sounds: our log says at 14:03:07.512 that you removed an account. If the envelope said 14:03:07.512 too, everybody could put the two together. So it has only the day. Two harmless things can give something away when somebody lays them side by side.

**Twenty at once.** A copy of the server takes twenty envelopes and says: these are mine for a minute. If it then waits ten seconds for each, one after the other, it needs more than three minutes, and another copy begins with the same ones. So it calls the bank about all twenty at the same time, and is done after ten seconds at most.

**Do it twice, and nothing breaks.** Suppose the bank hears us, but its answer gets lost. Then Payzo sends the same message again. For "this key is over", that is no problem: it stays over. When you design something that talks to others, ask of each message: what happens if it arrives twice?

**A slow bank is its own problem.** Home asks each bank for itself. If one is slow, you see the other balance at once. If the server had asked them all and then answered, the slowest bank would decide when you see anything.

**A new release and an old one, side by side.** While a new version goes out, the old one still runs for a few minutes, on the same database. The old one knows nothing about the line for each person. It would link an account, and the database would refuse it. So the database writes the first line by itself, with a **trigger**: a small rule that says "whenever somebody's first account comes in, it is the one that receives".

## How we know it works

- The tests sign in to the database as the server does, and try to break the rule: a second line, no line, somebody else's account. The database refuses each.
- Two requests are held back until both are there, and then let go together. Without the turns, one of them fails.
- One test cuts the bank off, removes an account, and looks at the bank's books: the permission is still there. Then a server starts whose clock is ten minutes ahead, and it is gone.
- One test keeps a copy of the key, removes the account, and then tries the key at the bank.
- One test links the same account again while the old key still waits in its envelope. The new link has to survive.
- One test gives an account a wife's name, lets the money arrive there, and looks up the number as somebody who wants to pay. Then it removes the husband's accounts, and looks once more.
- One test stops a copy of the server while it is telling the bank. Another copy has to finish the work.
- One test holds an account from another part of the server, which has a single connection, and removes the account at the same time. The removal has to wait.

## Try it yourself

- Link two accounts, and look at both tables: `docker compose exec postgres psql -U postgres payzo -c 'select * from banks.receiving_accounts' -c 'select id, customer_id, bank from banks.linked_accounts'`.
- Try to break the rule: `delete from banks.receiving_accounts`. What does the database say?
- Stop the bank with `docker compose stop test-bank`, and remove an account in the app. Look at `select bank, unused_since, tries, try_at from banks.unused_permissions`. Start the bank again, wait, and look once more.
- Look at the bank's side before and after: `docker compose exec postgres psql -U postgres test_bank_core -c 'select * from core.links'`.
- Point the line at nothing useful: `update banks.linked_accounts set bank = 'gone'` for the account where your money arrives. Open Home, and do what it says.
- Open Payzo in two windows. Remove an account in the first one, and then try to remove it in the second one. What do you read, and is it true?
