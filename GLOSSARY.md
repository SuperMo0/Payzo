# Payzo

Payzo sends lira from one bank account straight to another. These are words that could mean two things here. "Words" in `docs/spec.md` has the others.

## Payments

**Line**:
Money that a bank has booked in one account: out of it or into it, with the bank's own reference. A payment that went well has one at each of its two banks. The entries of the ledger have lines too, which are Payzo's own, so say which you mean.
_Avoid_: Booking, transaction

**Part that went back**:
Money of a payment that was completed, back in the payer's account or gone from the recipient's again. A payment can go back in several parts, and all of it can be one. The payment stays completed. In Arabic عادت إليك for the payer, and عادت من حسابك إلى المرسل for the recipient.
_Avoid_: Refund (a payment of its own, from a shop), reversal, chargeback

**Told**:
A payment of which a bank has said something by itself, without a question of ours. It is a hint, and only the bank's answer counts.
_Avoid_: Notified (people are notified, see ADR 0011), confirmed

**News**:
What a bank's gateway tells a partner by itself about a payment (`src/BankGateway/News`). Once Payzo has taken it, the payment is **told**. In the app, `News` (`news.ts`) is what an open app tells somebody about their money.
_Avoid_: Event (Payzo's own, see ADR 0011), notification

**Report**:
A reason why people have to look at a payment, or at a message of a bank. There is one for each payment and reason. #48 makes a case of it. A bank's daily report is something else.
_Avoid_: Alert, error

## Codes

**QR code**:
A picture that a camera reads. It says who gets the money, and nothing about them. In Arabic رمز, as people say it.
_Avoid_: Barcode, tag

**Own code**:
The one **QR code** of a person, which stays the same until they make a new one. The app calls it "my code", رمزي.
_Avoid_: Personal QR, payment code

**Code**, with nothing else:
The six digits that prove a phone number or an email address. Around the camera, where nobody could mean those, it is a **QR code**.
_Avoid_: OTP, password

**Scanning**:
Reading a **QR code** with the camera, or from a picture on the phone, and asking the server whose it is.
_Avoid_: Capturing
