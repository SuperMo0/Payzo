# Checks by hand, on real phones

Our tests play a phone, a face and a finger. Some things only a real phone can show: whether the question for your face comes up at all, and what happens on an app that stands on the home screen. So before each release to production, somebody goes through this list once on an iPhone and once on an Android phone. It takes about ten minutes for each. You don't need to know how to program.

**Until there is a production,** do it with the [demo](../deploy/demo/README.md), whose money is only for trying things out.

## Before you begin

- **The phone** has a face, a fingerprint or at least a code of its own, set up in its settings. On the iPhone use Safari, on the Android phone Chrome.
- **Two people.** Make up two Syrian mobile numbers, such as 0944 and six more digits. On the demo, the page shows the code to whoever asks for it. Sign the second person up in a private window or on another phone, link a test bank account for them too, and note their number. They only get money. If you know a test person who is on the demo already, take their number instead.
- Never use your real number, or a PIN that you use elsewhere.

Write down for each step: works, or what you saw instead. A picture of the screen helps.

## Paying with Face ID, on the iPhone

| | Do this | This must happen |
|---|---|---|
| 1 | Open the demo in Safari, tap **Share** and then **Add to Home Screen**. Open Payzo from the home screen | It opens without Safari's bars |
| 2 | Sign up as the first person. Payzo then offers Face ID: tap **تفعيل** / **Turn on** | The iPhone asks whether it may save a passkey, and looks at you |
| 3 | Link a test bank account. Pay the second person 750 lira: **إرسال** / **Send**, their number, the amount, **متابعة** / **Continue** | You see their full name, the amount, your account and "بلا رسوم" / "No fee", and an orange button for Face ID |
| 4 | Tap the orange button, and look at the phone | The iPhone asks at once, after this one tap. Then: "وصلت!" / "It's there!" |
| 5 | Prepare another 100 lira. Tap the orange button, and close the iPhone's question | "لم ينجح ذلك، ولم يُدفع شيء…" / "That didn't work, and nothing was paid…". Name and amount are still there |
| 6 | Tap the orange button again, and look at the phone | It is paid. You didn't type anything again |
| 7 | Prepare another 200 lira. Tap **استخدم رقمك السري** / **Use your PIN**, and type the PIN | It is paid |
| 8 | Prepare another 300 lira, and wait for two and a half minutes. Then tap the orange button | The iPhone doesn't ask any more. You are back at the amount, and read that more than two minutes went by |
| 9 | Leave the phone alone for five minutes. Then tap **فتح القفل** / **Unlock** | The iPhone looks at you, and you are where you were |
| 10 | Open **الحركات** / **Activity** | There are three payments, 750, 100 and 200, and no more |

## Paying with a fingerprint, on the Android phone

| | Do this | This must happen |
|---|---|---|
| 1 | Open the demo in Chrome, open Chrome's menu and add Payzo to the home screen. Open it from there | It opens without Chrome's bars |
| 2 to 7 | As on the iPhone, with your finger, your face or the phone's own code | The same |
| 8 | Prepare another 300 lira, tap the orange button, and press the phone's **Back** while it asks | Its question goes away, and nothing was paid |
| 9 | Leave the phone alone for five minutes. Then tap **فتح القفل** / **Unlock** | The phone asks for your finger, and you are where you were |
| 10 | Open **الحركات** / **Activity** | There are three payments, 750, 100 and 200, and no more |

If something is different, stop the release and open an issue with the phone's model, its version and what you saw.
