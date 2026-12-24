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
| `src/Payzo.Server/Modules/Payments/Carrying/PaymentCarrier.cs` | What follows from an answer, and what is noted if it couldn't be kept. |
| `tests/Payzo.Server.Tests/Payments` | What has to be true: `KeptMessageTests`, `KeepingFailsTests` for a database without room, `UncountedAnswerTests` for a bank with a wrong clock, and `OpenBankMessageTests` for the script. |
| `docs/adr/0010-kept-messages.md` | Why it is like this, and who has the key. |

## Ideas worth knowing

**Two keys instead of one.** With an ordinary lock, whoever can close it can open it: it is the same key. There is another kind. Think of a letterbox in the street. Everybody can put a letter in, and only the postman has the key to take them out. In a computer, that is a pair of keys. The **public** one only locks, and the **private** one only unlocks. The server has the public one. The private one was made on a computer that has never been online, and stays there.

So what does a thief get who breaks into our server? They see the messages that pass by while they are there. But the ten thousand from before are in the letterbox, and the server can't help them. It doesn't know how.

**A lock inside a lock.** Such a pair of keys is slow, and can lock only a few letters at a time. So for each message the server throws dice for a fresh ordinary key, locks the message with that, and locks only the small key with the public one. Then it forgets the small key. Nearly everything that is encrypted on the internet works in this way. It is called **hybrid encryption**.

**The seal and the envelope are two things.** The signature says *who wrote it*, and that nobody changed it. The lock says *who may read it*. A message here has both: the bank signs it, and then we put it, signature and all, into the locked envelope. We don't take the letter out of the signed one first. Otherwise we would keep our copy of what the bank said, and not the bank's word.

**First write it down, then do it.** A payment goes out in this order: note that it goes out, keep the message, send it. What if the disk is full, and the message can't be kept? Then it isn't sent. A payment that waits a minute is annoying. Money that moved without a trace is much worse.

With an answer it's the other way round. The bank says "done", and we can't keep that. So nothing ends, and we ask again in a moment. The bank has the answer for 90 days, so nothing is lost.

**Forgetting can cost money.** We first built that as "act as if we hadn't heard it". That was wrong, and it was the hardest mistake to find here. Read it slowly:

1. Payzo sends your payment, and the bank's reply gets lost on the way.
2. Payzo asks: "do you know this payment?" The bank says yes. But our disk is full, so the answer can't be kept, and we act as if we hadn't heard it.
3. The bank loses its books, and now says: "I don't know it."
4. Payzo tells you: "Not sent. Try again." You try again, and you have paid twice.

So two things in one answer have to be treated apart. *How it ended* needs a proof, and without one it doesn't count. *That the bank has it* is only a warning to ourselves, so we write it down at once, with or without the proof. **When something fails, ask for each thing which mistake would be the worse one.** Believing the warning too often means that somebody waits. Forgetting it once means that somebody pays twice.

**A wrong clock is no lie.** A bank signs each answer with the time. If its clock is an hour slow, every answer looks old, and an old answer could be a recording. So it ends nothing. But we keep it, because the signature is real. And we wrote a random number into our question, and the answer has that number in it. Nobody could have recorded it before we asked. So it does tell us one thing: the bank has the payment.

**Is it the same letter?** Every message has a number. If the bank isn't sure that we got one, it sends it again, with the same number. We shouldn't keep it twice. But what if somebody sends *another* message with an old number? So beside the number stands a **fingerprint** of the content: a short code that is the same only for the same text. The server can compare it without reading the message. And it is made with a secret. Otherwise a thief could guess: "was it account 1000 0001? Or 1000 0002?", work out the fingerprint of each guess, and see which one is right.

**A proof is only as good as the question it answers.** Somebody with rights over the database could write a false message, sign it with a key of their own, and put that key beside it. Then "the signature fits" is true, and worth nothing: it fits *their* key. Checking a signature without asking whose key it is, is like checking that a passport is real and not looking at the photo. So you get the fingerprint of the bank's key from the bank, and give it to the script. It says "the bank's key" or "NOT the bank's key". Without it, it says that nobody has checked.

**A letter can lie about itself.** The script first printed what stood in the message, just as it was. So a false message could have a line break in the name of its sender, and after it: "Signature: fits". You would have read that as the words of the script. There are worse signs: some tell a terminal to go back and write over what is there, and some turn the direction of a line. So now each such sign is printed as a number, like `\u{000a}`, and every line that comes from the message begins with `| `. **Whatever comes from outside must never look like your own voice.** The same mistake is behind many attacks on websites.

**Losing the key.** Then nobody can open these messages, ever. That sounds terrible, but look at what depends on them: nothing. Payments go on, the books are right. A key whose loss stops everything needs many copies. A key that opens everybody's secrets should have few. This one is of the second kind, so there are two copies, and no more.

## How we know it works

- **Another program opens them.** The server locks with Microsoft's library. The script uses only what comes with Node. If both had to make the same mistake to agree, that would be a strange accident.
- **With messages from real payments.** A test pays at the test bank, takes the rows out of the database, and opens each one with the script. It compares them with what went over the wire, letter by letter.
- **With a database that refuses.** Tests put a trap into the database, so that it won't take an order, or an answer, or takes forever. Then they look at the bank's own books: did money move? After that they let the bank forget the payment, and look at what Payzo tells the person.
- **With a thief's message.** A test writes "Signature: fits" into every place of a false message, and then reads what the script prints, line by line.
- **With the server's own rights.** A test signs in to the database as the server does, and tries to read, change and delete a message.

## Try it yourself

Start with a pair of keys of your own. By itself, a developer's computer uses a public key whose private half was thrown away. Think about why that is fine there, and terrible for real.

```sh
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 | openssl pkcs8 -topk8 -scrypt -out archive-key.pem
openssl req -x509 -key archive-key.pem -days 3650 -subj "/CN=payzo bank archive" -out archive.pem
node scripts/open-bank-message.mjs archive.pem
Keys__BankArchive="$(cat archive.pem)" docker compose up --build --wait
docker compose logs server-1 | grep "are kept for the private key"
```

`scrypt` is a slow way on purpose to make a key from your passphrase. You wait a moment once. Somebody who tries a million passphrases waits a million times. (A Mac has another `openssl` by itself, LibreSSL, which doesn't know it. Install OpenSSL there.) The third line says the fingerprint of your key, and the last one says for which key the server locks. If they aren't the same, the server has another key than you think, and you couldn't open anything.

Sign up, link a bank and pay somebody. Then take the last message out, and open it:

```sh
docker compose exec postgres psql --username postgres payzo --tuples-only --no-align \
  --command "select to_jsonb(m) from banks.kept_messages m order by kept_at desc limit 1" > message.json
openssl pkey -in archive-key.pem | node scripts/open-bank-message.mjs /dev/stdin message.json
```

- The script says that nobody has checked whose key it is. Now you are the test bank, and say the fingerprint of your own key. Give it to the script after `message.json`, if the message is from the bank. Then change one letter of it.

  ```sh
  grep --after-context 1 '"Signing"' src/TestBank/appsettings.Development.json | tail -n 1 |
    node -p 'JSON.parse(require("fs").readFileSync(0, "utf8"))' > bank.pem
  node scripts/open-bank-message.mjs bank.pem
  ```

- Which kinds of messages are there for one payment? Look at the column `kind`.
- Change one letter in the long text in `message.json` and open it again. Then undo that, and change a letter in `number` instead. Why does the script say something else each time?
- Give the server `archive-key.pem` and `archive.pem` together in `Keys__BankArchive`. What does it say?
- Look at your balance in the app, and then look for it in the table. Page 8 says why it isn't there.
- Remove `archive-key.pem`, `archive.pem`, `bank.pem` and `message.json` when you are done.
