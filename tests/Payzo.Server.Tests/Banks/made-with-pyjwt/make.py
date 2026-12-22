# Makes the two files beside it: an answer of a bank, signed, and the bank's public keys. It uses PyJWT, so that the tests
# don't only check our own reading of the standards. The private key is thrown away.
#
#   pip install pyjwt cryptography && python make.py
import base64
import hashlib
import json
from pathlib import Path

import jwt
from cryptography.hazmat.primitives.asymmetric import ec

here = Path(__file__).parent
key = ec.generate_private_key(ec.SECP256R1())
public = json.loads(jwt.algorithms.ECAlgorithm.to_jwk(key.public_key()))
# The key's name is its fingerprint (RFC 7638): only these four parts, in the order of the alphabet.
parts = json.dumps({name: public[name] for name in ("crv", "kty", "x", "y")}, separators=(",", ":"))
kid = base64.urlsafe_b64encode(hashlib.sha256(parts.encode()).digest()).rstrip(b"=").decode()

message = """<?xml version="1.0"?>
<ns:Document xmlns:ns="urn:iso:std:iso:20022:tech:xsd:camt.052.001.08"><ns:BkToCstmrAcctRpt>
  <ns:GrpHdr><ns:MsgId>A-1</ns:MsgId><ns:CreDtTm>2026-12-22T12:00:00</ns:CreDtTm><ns:OrgnlBizQry><ns:MsgId>Q-1</ns:MsgId></ns:OrgnlBizQry></ns:GrpHdr>
  <ns:Rpt>
    <ns:Id>R-1</ns:Id>
    <ns:Acct><ns:Id><ns:Othr><ns:Id>429511280739</ns:Id></ns:Othr></ns:Id></ns:Acct>
    <ns:Bal>
      <ns:Tp><ns:CdOrPrtry><ns:Cd>ITAV</ns:Cd></ns:CdOrPrtry></ns:Tp>
      <ns:Amt Ccy="SYP">1250.5</ns:Amt><ns:CdtDbtInd>CRDT</ns:CdtDbtInd><ns:Dt><ns:Dt>2026-12-22</ns:Dt></ns:Dt>
    </ns:Bal>
  </ns:Rpt>
</ns:BkToCstmrAcctRpt></ns:Document>"""
written = 1797940800  # 22 December 2026, 12:00 UTC
claims = {
    "iss": "https://bank.example/",
    "aud": ["payzo"],
    "iat": written,
    "exp": written + 300,
    "jti": "A-1",
    "in_reply_to": "Q-1",
    "message": message,
}
signed = jwt.encode(claims, key, algorithm="ES256", headers={"typ": "camt.052.001.08+jwt", "kid": kid})
(here / "answer.jwt").write_text(signed)
(here / "keys.json").write_text(json.dumps({"keys": [{**public, "kid": kid, "use": "sig", "alg": "ES256"}]}, indent=2) + "\n")
