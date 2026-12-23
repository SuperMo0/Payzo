# 17. A letterbox that only takes letters in

Ticket [#36](https://github.com/SuperMo0/Payzo/issues/36), its second part. Page 15 is about the first one.

## What it does

Payzo and the banks talk by signed messages: "please pay Huda 750", "done, here is the line in our books". From now on, Payzo keeps every one of them about a payment. One day a bank may say "we never got that order". Then somebody takes the message out and shows it, with the bank's own signature on the answer.

These messages have account numbers in them. So they are locked, and here is the odd part: **the server that locks them can't open them again.** Nobody on the server can.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Banks/Keeping` | The table, and the one method that adds a message to it. |
| `src/Payzo.Server/Modules/Banks/Connections/Gateway/GatewayConnection.cs` | Where orders and questions go out and answers come in. Both are kept here. |
| `scripts/open-bank-message.mjs` | Opens one, on a computer without internet. |
| `tests/Payzo.Server.Tests/Payments/KeptMessageTests.cs` | What has to be true about all of this. |
| `docs/adr/0010-kept-messages.md` | Why it is like this, and who has the key. |

## Ideas worth knowing

**Two keys instead of one.** With an ordinary lock, whoever can close it can open it: it is the same key. There is another kind. Think of a letterbox in the street. Everybody can put a letter in, and only the postman has the key to take them out. In a computer, that is a pair of keys. The **public** one only locks, and the **private** one only unlocks. The server has the public one. The private one was made on a computer that has never been online, and stays there.

So what does a thief get who breaks into our server? They see the messages that pass by while they are there. But the ten thousand from before are in the letterbox, and the server can't help them. It doesn't know how.

**A lock inside a lock.** Such a pair of keys is slow, and can lock only a few letters at a time. So for each message the server throws dice for a fresh ordinary key, locks the message with that, and locks only the small key with the public one. Then it forgets the small key. Nearly everything that is encrypted on the internet works in this way. It is called **hybrid encryption**.

**The seal and the envelope are two things.** The signature says *who wrote it*, and that nobody changed it. The lock says *who may read it*. A message here has both: the bank signs it, and then we put it, signature and all, into the locked envelope. We don't take the letter out of the signed one first. Otherwise we would keep our copy of what the bank said, and not the bank's word.

**First write it down, then do it.** A payment goes out in this order: note that it goes out, keep the message, send it. What if the disk is full, and the message can't be kept? Then it isn't sent. A payment that waits a minute is annoying. Money that moved without a trace is much worse.

With an answer it's the other way round. The bank says "done", and we can't keep that. So we act as if we hadn't heard it, and ask again in a moment. The bank has the answer for 90 days, so nothing is lost.

But there is one exception, and it was the hardest thing to find here. The bank says "I have your order", and *that* can't be kept. If we forgot that too, and the bank then lost its books and said "I never had that payment", we would tell you "not sent, try again". And you would pay twice. So Payzo remembers that the bank has it, even without the proof. **When something fails, ask for each case which mistake would be the worse one.**

**Is it the same letter?** Every message has a number. If the bank isn't sure that we got one, it sends it again, with the same number. We shouldn't keep it twice. But what if somebody sends *another* message with an old number? So beside the number stands a **fingerprint** of the content: a short code that is the same only for the same text. The server can compare it without reading the message. And it is made with a secret. Otherwise a thief could guess: "was it account 1000 0001? Or 1000 0002?", work out the fingerprint of each guess, and see which one is right.

**A proof is only as good as the question it answers.** Somebody with rights over the database could write a false message, sign it with a key of their own, and put that key beside it. The script would say "the signature fits". That is true, and worth nothing: it fits *their* key. So the script also prints the fingerprint of the key, and you compare it with the one that the bank gave us. Checking a signature without asking whose key it is, is like checking that a passport is real and not looking at the photo.

**Losing the key.** Then nobody can open these messages, ever. That sounds terrible, but look at what depends on them: nothing. Payments go on, the books are right. A key whose loss stops everything needs many copies. A key that opens everybody's secrets should have few. This one is of the second kind, so there are two copies, and no more.

## How we know it works

- **Another program opens them.** The server locks with Microsoft's library. The script uses only what comes with Node. If both had to make the same mistake to agree, that would be a strange accident.
- **With messages from real payments.** A test pays at the test bank, takes the rows out of the database, and opens each one with the script. It compares them with what went over the wire, letter by letter.
- **With a database that refuses.** Tests put a trap into the database, so that it won't take an order, or an answer. Then they look at the bank's own books: did money move?
- **With the server's own rights.** A test signs in to the database as the server does, and tries to read, change and delete a message.

## Try it yourself

Start with a pair of keys of your own. By itself, a developer's computer uses a public key whose private half was thrown away. Think about why that is fine there, and terrible for real.

```sh
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -aes-256-cbc -out archive-key.pem
openssl req -x509 -key archive-key.pem -days 3650 -subj "/CN=payzo bank archive" -out archive.pem
Keys__BankArchive="$(cat archive.pem)" docker compose up --build --wait
```

Sign up, link a bank and pay somebody. Then take the last message out, and open it:

```sh
docker compose exec postgres psql --username postgres payzo --tuples-only --no-align \
  --command "select to_jsonb(m) from banks.kept_messages m order by kept_at desc limit 1" > message.json
openssl pkey -in archive-key.pem | node scripts/open-bank-message.mjs /dev/stdin message.json
```

- Which kinds of messages are there for one payment? Look at the column `kind`.
- Change one letter in the long text in `message.json` and open it again. Then undo that, and change a letter in `number` instead. Why does the script say something else each time?
- Give the server `archive-key.pem` and `archive.pem` together in `Keys__BankArchive`. What does it say?
- Look at your balance in the app, and then look for it in the table. Page 8 says why it isn't there.
- Remove both files when you are done.
