#!/usr/bin/env node
// Opens one message that Payzo kept, from a bank or to one, and checks its
// signature (docs/adr/0010-kept-messages.md). It is for a computer without
// internet: it needs nothing but Node, and it is one file, so that whoever has
// the key can read all of it first.
//
//   openssl pkey -in archive-key.pem |
//     node open-bank-message.mjs /dev/stdin message.json
//
// openssl asks for the passphrase of the key. message.json is one row of the
// table banks.kept_messages, as PostgreSQL's to_jsonb writes it.
//
// It ends with 0 if everything fits, and with 1 if something doesn't.
import {
  constants,
  createDecipheriv,
  createHash,
  createHmac,
  createPrivateKey,
  createPublicKey,
  privateDecrypt,
  timingSafeEqual,
  verify,
} from "node:crypto"
import { readFileSync } from "node:fs"

const bytesOf = (part) => Buffer.from(part, "base64url")
const jsonOf = (part) => JSON.parse(bytesOf(part).toString("utf8"))

/** The fingerprint by which both sides call a key (RFC 7638). */
function fingerprintOf(key) {
  const { kty, n, e, crv, x, y } = key.export({ format: "jwk" })
  const members = kty === "RSA" ? { e, kty, n } : { crv, kty, x, y }
  return createHash("sha256")
    .update(JSON.stringify(members))
    .digest("base64url")
}

/**
 * Takes the signed message out of what only this key opens: a JWE (RFC 7516)
 * with RSA-OAEP and A256CBC-HS512 (RFC 7518, sections 4.3 and 5.2.5).
 */
function unlock(message, privateKey) {
  const [header, lockedKey, start, text, tag] = message.split(".")
  const { alg, enc, kid, zip } = jsonOf(header)
  if (alg !== "RSA-OAEP" || enc !== "A256CBC-HS512" || zip !== undefined) {
    throw new Error("It is locked in a way that this script doesn't know.")
  }

  const ours = fingerprintOf(privateKey)
  if (kid !== ours) {
    throw new Error(`It is locked for the key ${kid}, and this one is ${ours}.`)
  }

  const secret = privateDecrypt(
    {
      key: privateKey,
      padding: constants.RSA_PKCS1_OAEP_PADDING,
      oaepHash: "sha1", // what RSA-OAEP means there
    },
    bytesOf(lockedKey),
  )
  const headerBits = Buffer.alloc(8)
  headerBits.writeBigUInt64BE(BigInt(header.length * 8))
  const right = createHmac("sha512", secret.subarray(0, 32))
    .update(header)
    .update(bytesOf(start))
    .update(bytesOf(text))
    .update(headerBits)
    .digest()
    .subarray(0, 32)
  const given = bytesOf(tag)
  if (given.length !== right.length || !timingSafeEqual(given, right)) {
    throw new Error("Somebody has changed it since it was locked.")
  }

  const lock = createDecipheriv(
    "aes-256-cbc",
    secret.subarray(32),
    bytesOf(start),
  )
  return Buffer.concat([lock.update(bytesOf(text)), lock.final()]).toString()
}

/** What is wrong between the row and the signed message in it. */
function problemsIn(row, signed, key) {
  const [start, content, signature] = signed.split(".")
  const [header, claims] = [jsonOf(start), jsonOf(content)]
  const isSigned =
    header.alg === "ES256" ||
    verify(
      "sha256",
      Buffer.from(`${start}.${content}`),
      { key, dsaEncoding: "ieee-p1363" },
      bytesOf(signature),
    )
  return [
    !isSigned && "The signature DOES NOT FIT the key that stands beside it.",
    (claims.iss !== row.sender ||
      claims.jti !== row.number ||
      header.typ !== `${row.kind}+jwt`) &&
      "It IS NOT THE MESSAGE that the row says: sender, number or kind differ.",
  ].filter(Boolean)
}

const timeOf = (seconds) => new Date(seconds * 1000).toISOString()

/** A bank's text can't move the cursor and write over what stands here. */
const harmless = (text) =>
  text.replace(
    /[^\P{Cc}\n\t]/gu,
    (sign) => `\\u${sign.charCodeAt(0).toString(16).padStart(4, "0")}`,
  )

/**
 * For a question about a payment and its answer, ISO has no message. They are
 * JSON, and the answer has the bank's XML in it, full of signs like \u003C.
 */
function readable(text) {
  try {
    return Object.entries(JSON.parse(text))
      .map(([name, value]) => `${name}: ${value}`)
      .join("\n")
  } catch {
    return text
  }
}

function open(keyFile, messageFile) {
  const row = JSON.parse(readFileSync(messageFile, "utf8"))
  const signed = unlock(row.message, createPrivateKey(readFileSync(keyFile)))
  const key = createPublicKey({ key: row.checked_with, format: "jwk" })
  const problems = problemsIn(row, signed, key)
  const claims = jsonOf(signed.split(".")[1])
  console.log(
    harmless(`From:       ${claims.iss}
To:         ${claims.aud}
Written:    ${timeOf(claims.iat)}, counted until ${timeOf(claims.exp)}
Kind:       ${row.kind}
Number:     ${claims.jti}
Answers:    ${claims.in_reply_to ?? "nothing"}
Signed by:  ${fingerprintOf(key)}
Signature:  ${problems.length === 0 ? "fits" : problems.join(" ")}
This stands only in the row, and nobody has signed it:
Kept:       ${row.kept_at}
Payment:    ${row.payment_id ?? "not known"}
Reported:   ${row.report ?? "no"}

${readable(claims.message)}

The signed message, as it came:
${signed}`),
  )
  return problems.length === 0
}

const files = process.argv.slice(2)
if (files.length !== 2) {
  console.error("Usage: node open-bank-message.mjs <private key> <message>")
  process.exitCode = 1
} else {
  try {
    process.exitCode = open(...files) ? 0 : 1
  } catch (error) {
    console.error(`It can't be opened. ${error.message}`)
    process.exitCode = 1
  }
}
