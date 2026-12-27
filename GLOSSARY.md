# Payzo

Payzo sends lira from one bank account straight to another. These are words that could mean two things here. "Words" in `docs/spec.md` has the others.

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
_Avoid_: Reading, capturing
