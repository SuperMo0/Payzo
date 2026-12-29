# 25. Pay with your face

Ticket [#35](https://github.com/SuperMo0/Payzo/issues/35). [Page 6](06-lock-and-face-id.md) is about opening the app with Face ID, and [page 12](12-sending-money.md) about paying with the PIN. This one puts the two together.

## What it does

Ahmad types 750 lira for Lama. He sees her full name, the amount and "no fee", taps one button, looks at his phone, and it is paid. If that doesn't work, or he doesn't want it, his PIN is one tap away on the same page, and nothing that he typed is lost. Whoever has no Face ID on sees what they saw before.

There is one more thing, which Ahmad doesn't see. His bank now gets a proof that he approved exactly this payment, and it can check that proof itself.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Accounts/Passkeys/PaymentSignatures.cs` | Asks a phone to sign a payment, and checks what it signed. |
| `src/Payzo.Server/Modules/Banks/Contracts/PaymentTerms.cs` | The text about a payment whose fingerprint the phone signs. |
| `tests/Payzo.Server.Tests/Payments/FaceIdTests.cs` | Every way in which it must not work. A good place to start reading. |
| `tests/Payzo.Server.Tests/Payments/BankCheck.cs` | Checks the proof as a bank would. |
| `web/apps/payzo/src/features/payments/phone-signature.ts` | Gets what the phone has to sign before the tap, and asks the phone. |
| `web/apps/payzo/src/features/payments/ask-phone.tsx` | The page with the button. |
| `docs/checks-by-hand.md` | What only a real phone can show. |

## Ideas worth knowing

**A password is a secret that you give away.** Think of what happens to your PIN. You type it, it travels to us, and we compare it. For a moment it is under your fingers, on its way and in our server. Somebody who stands in the wrong place sees it once, and from then on they can do what you can.

A signature works the other way round. Your phone has a secret key, and that key never leaves the phone. We send the phone a text, and it sends back the text with a signature under it. We have only the other half of the key, which can check signatures and can't make any. So if somebody sees everything that goes back and forth, and even steals all that we have, they still can't sign anything. When you can choose, don't ask people to send you a secret. Ask them to do something that only somebody with the secret can do.

**What exactly does the phone sign?** For opening the app, a random number is enough: "sign this, so that I know that it's you". For a payment that would be too little. A signature under a random number says "I was here". It doesn't say "I pay Lama 750 lira".

So the text ends with a fingerprint of the payment (a **hash**): a short number that is worked out from Ahmad's account, Lama's account, the amount and the fee. Change one digit of the amount, and it is a completely different number. The phone doesn't understand any of this. But the signature is now under *this* payment and no other.

**Who believes whom?** Until now, Ahmad's bank read in our message: "Payzo checked the PIN". It had to take our word for it. Now the message has the signature in it, the key that checks it, and everything that the fingerprint is made of. The bank puts the text together from the payment that it is asked to make, works out the fingerprint, and looks whether that is what the phone signed. If we had sent 7,500 by mistake, it wouldn't fit.

A good proof is one that works without the person who shows it to you. That is why the test for this has nothing but the message and the key. It doesn't ask our program anything.

But look at what it doesn't prove. The key comes from us as well. Somebody who has taken over our whole server could make up a key and sign with it. The bank would notice that only if it had got Ahmad's key long before, on another way. We wrote that down as not solved. It is better to say what a lock doesn't stop than to be proud of it.

**A fingerprint can give a secret away.** This one surprised us. A hash can't be turned around: nobody can work out the payment from the number. That is true, and it isn't enough. Ahmad's phone sees the fingerprint, and Ahmad knows nearly everything in it: his own account, the amount, the fee. Only Lama's account number is missing, and it has twelve digits. So a program can simply *try* all of them, until one gives the same fingerprint. Then Ahmad knows Lama's bank account, and she never gave it to him.

The cure is a random number that is mixed into the text, a **salt**. Ahmad's phone doesn't get it, so there is nothing to compare with any more. The bank gets it, because it has to check. Whenever you publish the hash of something, ask yourself: how many possibilities are there? If a computer can try them all, the hash is as good as the thing itself.

**The iPhone wants a tap.** A web page may not simply open the question for your face. The iPhone allows it only right after you have touched something, or else any page could bother you with it. Our first idea was: you tap, we ask our server what has to be signed, and then we ask the phone. But on a slow connection the answer of the server can take many seconds, and by then the tap is too long ago.

So we ask the server when the page opens, while you are still reading Lama's name. When you tap, everything is there. This helps in many places: do the slow thing while the person is busy with something else. But then you need an answer to a new question: what if it gets old while they read?

**When something doesn't work, say only what you know.** Ahmad has the same payment open in two windows. Each window has asked the server for something to sign, and only the newest one counts. So in the older window he taps, looks at the phone, his face is right, and the server still says no.

It would be easy to write "we couldn't recognise you". That would be wrong, and a little frightening. The app can't tell whether it was the wrong face, an old question, or a finger that slipped. So it says what is certain: that didn't work. And while Ahmad reads that, it has already fetched a new question, so the next tap works.

Our first sentence went on: "and nothing was paid". That sounds kind, and it was true for this window. But Ahmad has two of them, and maybe he has just paid in the other. Or his first try got lost on its way to us and arrives a moment later. Somebody who reads "nothing was paid" goes and pays in cash. We found this only when somebody else read our code and asked one question about each sentence: is there any order of events in which this is a lie?

**A thief has the ticket, but not the face.** Five wrong PINs on a phone, and from then on the right PIN pays nothing there: maybe somebody has copied the ticket that keeps Ahmad signed in, and is guessing. That is a good rule, and it hits Ahmad too. With Face ID it needn't. The thief has a copy of the ticket, and the key is still in Ahmad's phone. So Face ID goes on paying there, and the PIN doesn't. If you have a rule that is hard on honest people, ask what exactly the thief is missing.

**A tool that was too clever.** The library that fetches data for us draws a page again only if something changes that the page has *used while it was drawn*. That saves a lot of work. But we looked at the answer only later, inside the tap. So the page never heard that the answer had come, and asked again after each tap. Everything seemed to work, only a little slower, and an iPhone might have said no. The test with the two windows found it: the older one paid, and it shouldn't have been able to, because it had quietly asked again at the tap. Now a test also counts how often the server is asked. If something has to happen *before* a tap, a test has to look before the tap.

## How we know it works

- **The bank's check** uses the message and the key, and nothing of ours. It is written after the public standard, not after our program.
- **Everything that must fail:** another payment, another person, another phone of the same person, a page that isn't ours, nobody in front of the phone, a question that is old, used or meant for something else, a key that somebody turned off a moment ago.
- **What the phone gets:** a test looks through all of it for Lama's account number and for the salt, and then tries to guess.
- **A real Chrome with a made-up face:** it has real keys and really signs. The test closes the question, lets a stranger look, opens a second window, breaks the connection in the middle, and leaves the page while the phone still asks.
- **What no test can do** is in `docs/checks-by-hand.md`: a real iPhone, a real Android phone, and a real person.

## Try it yourself

- Start Payzo, open it in Chrome, and open the developer tools. Under **More tools** you find **WebAuthn**: add an authenticator of the kind "internal" with user verification. Turn Face ID on in **Me**, and pay somebody.
- Look at the request to `/api/v1/payments` there. Which part is the signature? Take `clientDataJSON`, decode it (it is base64), and find the challenge.
- In `PaymentTerms`, let the fee always be 0. Which test notices? And why not the one in which the bank checks a real payment?
- In `PaymentSignatures`, use the first half of the challenge as the salt. Everything still works, and the bank is happy. Which test isn't, and what would Ahmad know now?
- In `phone-signature.ts`, write `staleTime: 0`. Watch the network while you switch to another window and back. What happens to the question in the other one?
