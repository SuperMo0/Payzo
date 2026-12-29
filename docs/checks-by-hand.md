# Checks by hand, on real phones

Our tests play a phone, a face and a finger. Some things only a real phone can show: whether the question for your face comes up at all, and what happens in an app that stands on the home screen. So before each release to production, somebody goes through this list once on an iPhone and once on an Android phone. It takes about 15 minutes for each. You don't need to know how to program.

**Until there is a production,** do it with the demo, whose money is only for trying things out. Its address is at the top of our [front page](../README.md).

## Before you begin

- **The phone** has a face, a fingerprint or at least a code of its own, set up in its settings. On the iPhone use Safari, on the Android phone Chrome.
- **Your number:** make one up, such as 0944 and six more digits. Nothing is sent: the page shows you the code. Never use your real number, or a PIN that you use elsewhere.
- **Whom you pay:** `0944 100 200`, a test person who is always there.

**"Pay 750 lira" means here:** on Home, tap **إرسال** / **Send**, then **رقم الهاتف** / **Phone number**. Type `0944 100 200`, wait for the name, and tap **متابعة** / **Continue**. Type 750, and tap **متابعة** / **Continue** again. After a payment, **تم** / **Done** leads back to Home.

Write down for each step: works, or what you saw instead. A picture of the screen helps.

## Paying with Face ID, on the iPhone

| | Do this | This must happen |
| --- | --- | --- |
| 1 | Open the demo in Safari, tap **Share** and then **Add to Home Screen**. Open Payzo from the home screen | It opens without Safari's bars |
| 2 | Sign up. After the PIN, Payzo offers Face ID: tap **تفعيل** / **Turn on** | The iPhone asks whether it may save a passkey, and looks at you |
| 3 | Tap **اربط حسابي** / **Link my bank**, choose a bank, open a test account there, and agree | You are back on Home, with 250,000 test lira |
| 4 | Pay 750 lira, up to the page with the orange button | You see the full name, the amount, your account and "بلا رسوم" / "No fee" |
| 5 | Tap the orange button, and look at the phone | The iPhone asks at once, after this one tap. Then: "وصلت!" / "It's there!" |
| 6 | Pay 100 lira. Tap the orange button, and close the iPhone's question | "لم ينجح ذلك…" / "That didn't work…". Name and amount are still there |
| 7 | Tap the orange button again, and look at the phone | It is paid. You didn't type anything again |
| 8 | Pay 200 lira, but tap **استخدم رقمك السري** / **Use your PIN**, and type your PIN | It is paid |
| 9 | Pay 300 lira, but wait for two and a half minutes on the page with the orange button. Then tap it | The iPhone doesn't ask any more. You are back at the amount, and read that more than two minutes went by |
| 10 | Tap the arrow until you are on Home. Leave the phone alone for more than five minutes. Then unlock the phone itself, and tap **فتح القفل** / **Unlock** | The iPhone looks at you, and you are on Home |
| 11 | Open **الحركات** / **Activity** | There are three payments, 750, 100 and 200, and no more |

## Paying with a fingerprint, on the Android phone

| | Do this | This must happen |
| --- | --- | --- |
| 1 | Open the demo in Chrome, open Chrome's menu and add Payzo to the home screen. Open it from there | It opens without Chrome's bars |
| 2 to 8 | As on the iPhone, with your finger, your face or the phone's own code | The same |
| 9 | Pay 300 lira, tap the orange button, and press the phone's **Back** while it asks | Its question goes away, and you still see the payment |
| 10 and 11 | As on the iPhone | The same |

If something is different, stop the release and open an issue with the phone's model, its version and what you saw.
