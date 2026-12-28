# 22. A picture that a machine can read, and why it says so little

Ticket [#41](https://github.com/SuperMo0/Payzo/issues/41). Until now you needed somebody's phone number to pay them.

## What it does

- **Receive** shows your own code, with your full name below it. You can hold it up, or share it as a picture.
- **Scan** opens the camera. Hold it in front of somebody's code, and their full name stands there. Then come the amount and the PIN, as always.
- Did you get the code in a chat? Nobody can film their own screen, so Scan also reads a picture from your phone.
- While you show your code and somebody pays, the money falls right on it.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Payments/QrCodes/EmvQrCode.cs` | The format, with its checksum. |
| `src/Payzo.Server/Modules/Payments/QrCodes/QrCodeText.cs` | What stands in a code of Payzo. |
| `src/Payzo.Server/Modules/Payments/QrCodes/QrCodeStore.cs` | Which code is whose. |
| `web/apps/payzo/src/features/receive/my-code.tsx` | The page with your code. |
| `web/apps/payzo/src/features/payments/scan/` | The camera, and what reads the codes. |
| `docs/adr/0012-qr-codes.md` | Why it is like this, with everything we measured. |

## Ideas worth knowing

### What the squares are

A **QR code** is a text, written in squares. Dark is 1, light is 0. The three large squares in the corners are no text: they tell the camera where the code is, and which way is up. That's why it can also be read upside down.

Some of the squares repeat what the others say, in a clever way. If a finger or a scratch covers a seventh of them, the text can still be worked out.

The text in yours looks like this:

```text
00 02 01 · 01 02 11 · 26 62 … · 52 04 0000 · 53 03 760 · 58 02 SY · 59 05 Payzo · 60 02 SY · 63 04 2B6A
```

It's a row of drawers. Each has a number, then how long its content is, then the content. Drawer 53 is the currency, and 760 is the number of the Syrian pound. We didn't invent this. EMVCo wrote it down, the company behind the chips on bank cards, and shops in many countries have codes like that at the till.

The last drawer is a **checksum**: a small sum over all the rest. If one letter was read wrong, the sum doesn't come out right, and Payzo says "this code is damaged" instead of paying a stranger.

### Why your name isn't in it

In drawer 26 there is only a long random number. Not your name, not your phone number, not your account.

Think of a sticker with a code at a shop's till. Somebody comes at night and sticks another one over it. If the name stood in the code, they would simply write the shop's name into theirs. The checksum doesn't help: everybody can do that sum.

So the code only says "ask Payzo about this number". The answer comes from our server, and that has the name from the bank. **That name nobody can write into a picture.** The app shows it large and alone, before the amount. That's the moment to look: is this really the person in front of me?

And there's a second reason. People share their code, print it, put it on a wall. Whoever finds it learns nothing from it.

### Twenty strangers a day, and why this doesn't count

You can look up 20 new phone numbers a day. Otherwise somebody could type one after the other and write down all the names.

Scanning doesn't use up the 20. Phone numbers can be tried out: there are a few million. Of our random numbers there are 340 undecillion, which is a 34 with 37 zeros. Whoever has one got it from its owner.

### The camera

A camera that stays on by mistake is the worst thing such an app could do. So it hangs on a **signal**, like a lamp on a pull cord. Whoever leaves the page pulls the cord. So does the lock after five minutes, and another app that comes to the front, and the first Payzo code that was read. There's one tricky case: you open Scan, the browser asks "may it use the camera?", you go somewhere else, and only then say yes. The camera comes on, and nobody needs it any more. The app looks at the cord again right then, and switches it off at once.

**What if it's another code?** Perhaps the one for the Wi-Fi of a café. The password stands in that one! So your phone looks first whether our own number is in the text. If not, it says "this isn't a Payzo code", and the text never leaves your phone.

### Two readers

Android phones can read QR codes by themselves, and a web page may ask them to. iPhones don't offer that to web pages. So we bring a reader along, and only for phones that need it.

It's written in C++, a language that browsers don't speak. A translation called **WebAssembly** runs there at nearly full speed. But our app has house rules for the browser, and one says: no WebAssembly. We could have struck that rule out for everybody. Instead the reader works in a room of its own, a **worker**, with its own house rules. In there it gets pictures and gives back texts, and it can't touch the page, your name or your money.

## How we know it works

- **A film in front of the camera.** Chrome can play a file in place of a camera. So the test photographs the code on one person's page, a bit crooked and pale, makes a film of it, and holds that in front of the other person's app.
- **Somebody else reads it.** If we checked our code with our own reader, both could have the same mistake. So a second one, which has nothing to do with the first, reads the page and the picture that you share.
- **Every letter once.** One test takes a good code and changes one letter in it, then the next, until each of the 122 has had its turn. Then it leaves each out. None of the 244 may lead to anybody.
- **A forger who can do sums.** Another changes the currency, the name or the order, and makes the checksum right again. Refused all the same.
- **414 bad photos.** Before we decided how the code looks, we made it small, blurred, pale and crooked, and let six readers try. That's why there's no logo in the middle and why the squares aren't round, although it would be prettier.
- **What no test here can show:** a real cheap phone in a real dark shop. Please try yours.

## Try it

1. Open the demo in two windows, one of them private. Sign up in both, and link a test account in each.
2. Tap **Receive** in the first. Save the picture of your code.
3. Tap **Scan** in the second, then **From a picture**, and choose it. Whose name is there?
4. Send something, and keep an eye on the first window.
5. Now with your phone: open Scan on it, and aim it at the code on your computer. Then aim it at the code on a parcel or a menu.
6. Read your own code with the normal camera of your phone. You'll see the row of drawers from above. Can you find the 760?
