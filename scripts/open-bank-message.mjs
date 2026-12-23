#!/usr/bin/env node
// Opens one message that Payzo kept, from a bank or to one, and checks its
// signature (docs/adr/0010-kept-messages.md). It is for a computer without
// internet: it needs nothing but Node, and it is one file, so that whoever has
// the key can read all of it first.
//
//   openssl pkey -in archive-key.pem |
//     node open-bank-message.mjs /dev/stdin message.json [fingerprint]
//
// openssl asks for the passphrase of the key. message.json is one row of the
// table banks.kept_messages, as PostgreSQL's to_jsonb writes it. The fingerprint
// is that of the bank's key, from the bank itself or from its contract: without
// it, nobody has checked whose key it is that fits the signature.
//
// It ends with 0 if everything that it could check fits, and with 1 if not.
//
//   node open-bank-message.mjs archive.pem
//
// only says the fingerprint of a key or of a certificate, to compare it with the
// one that the server names when it starts.
//
// Whatever stands in a message may be a lie, and written to look like the words
// of this script. So nothing of it is printed as it is: a field goes through
// `field`, and a text through `marked`.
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

const USAGE = `openssl pkey -in <private key> | node open-bank-message.mjs /dev/stdin <message> [<fingerprint of the bank's key>]`
const CHANGED = "Somebody has changed it since it was locked."

/** What went wrong, in words for the person who uses this. */
class Problem extends Error {}

const bytesOf = (part) => Buffer.from(part, "base64url")
const jsonOf = (part) => JSON.parse(bytesOf(part).toString("utf8"))

/** Tries something that Node explains only to programmers. */
function orSay(words, run) {
  try {
    return run()
  } catch {
    throw new Problem(words)
  }
}

const asNumber = (sign) =>
  `\\u{${sign.codePointAt(0).toString(16).padStart(4, "0")}}`

/**
 * One line without anything that a terminal obeys, that can't be seen, or that
 * turns the direction of a text: control characters, line breaks, and Unicode's
 * marks for that. They are written as numbers, so nobody overlooks them.
 */
const shown = (text) => String(text).replace(/[\p{C}\p{Zl}\p{Zp}]/gu, asNumber)

const cut = (line, most) =>
  line.length > most ? `${line.slice(0, most)}… (shortened)` : line

/**
 * Names, numbers and addresses, which are plain letters. So short that none
 * reaches the next line of the screen, where it could begin like one of ours.
 */
const field = (value) =>
  cut(String(value).replace(/[^\x20-\x7e]/gu, asNumber), 64)

/** A text of any length. Each of its lines has a mark that no line of ours has. */
const marked = (text) =>
  text
    .split("\n")
    .map((line, i) => (i === 0 ? `| ${shown(line)}` : shown(line)))
    .join("\n")

/** The fingerprint by which both sides call a key (RFC 7638). */
function fingerprintOf(key) {
  const { kty, n, e, crv, x, y } = key.export({ format: "jwk" })
  const members = kty === "RSA" ? { e, kty, n } : { crv, kty, x, y }
  return createHash("sha256")
    .update(JSON.stringify(members))
    .digest("base64url")
}

function readKey(file) {
  const pem = readFileSync(file, "utf8")
  if (pem.trim() === "") {
    throw new Problem(
      "There is no key in the first file. If openssl has just asked for a passphrase, that was a wrong one.",
    )
  }

  if (/^\s*[[{]/.test(pem)) {
    throw new Problem(
      `The two files are the wrong way round: first the key, then the message. ${USAGE}`,
    )
  }

  if (pem.includes("NOTHING")) {
    throw new Problem(
      `The key still has its passphrase, and openssl takes it off: ${USAGE}`,
    )
  }

  return orSay(
    "There is no private key in the first file, or it isn't whole.",
    () => createPrivateKey(pem),
  )
}

function readRow(file) {
  const text = readFileSync(file, "utf8")
  if (text.includes("-----BEGIN")) {
    throw new Problem(
      `The two files are the wrong way round: first the key, then the message. ${USAGE}`,
    )
  }

  const row = JSON.parse(text)
  if (Array.isArray(row)) {
    throw new Problem(
      `These are ${row.length} rows. It opens one at a time: put each into a file of its own.`,
    )
  }

  if (
    typeof row?.message !== "string" ||
    typeof row.checked_with !== "object"
  ) {
    throw new Problem("The second file isn't a row of banks.kept_messages.")
  }

  return row
}

/**
 * Takes the signed message out of what only this key opens: a JWE (RFC 7516)
 * with RSA-OAEP and A256CBC-HS512 (RFC 7518, sections 4.3 and 5.2.5).
 */
function unlock(message, privateKey) {
  const [header, lockedKey, start, text, tag, ...more] = message.split(".")
  const { alg, enc, kid, zip } = orSay(
    "What the row has as its message isn't one that Payzo has locked.",
    () => ({ ...jsonOf(header) }),
  )
  if (
    tag === undefined ||
    more.length > 0 ||
    alg !== "RSA-OAEP" ||
    enc !== "A256CBC-HS512" ||
    zip !== undefined
  ) {
    throw new Problem("It is locked in a way that this script doesn't know.")
  }

  const ours = fingerprintOf(privateKey)
  if (kid !== ours) {
    throw new Problem(
      `It is locked for the key ${field(kid)}, and this one is ${ours}.`,
    )
  }

  const secret = orSay(CHANGED, () =>
    privateDecrypt(
      {
        key: privateKey,
        padding: constants.RSA_PKCS1_OAEP_PADDING,
        oaepHash: "sha1", // what RSA-OAEP means there
      },
      bytesOf(lockedKey),
    ),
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
  if (
    secret.length !== 64 ||
    given.length !== right.length ||
    !timingSafeEqual(given, right)
  ) {
    throw new Problem(CHANGED)
  }

  const lock = createDecipheriv(
    "aes-256-cbc",
    secret.subarray(32),
    bytesOf(start),
  )
  return Buffer.concat([lock.update(bytesOf(text)), lock.final()]).toString()
}

/** What is wrong between the row and the signed message in it. */
function problemsIn(row, signed, header, claims, key) {
  const [start, content, signature] = signed.split(".")
  const isSigned =
    header.alg === "ES256" &&
    key.asymmetricKeyDetails?.namedCurve === "prime256v1" &&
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

/** Whether it is the key that somebody expects, and what the script says to that. */
function compare(kind, fingerprint, expected) {
  // Only Payzo orders payments and asks about them.
  const whose = /^(pain\.001\.|payment-question$)/.test(kind)
    ? "Payzo's"
    : "the bank's"
  if (expected === undefined) {
    return {
      fits: true,
      words: `NOBODY HAS CHECKED whose key this is. Everybody can make one and sign with it. Get the fingerprint of ${whose} key from its owner, and give it to this script after the message.`,
    }
  }

  return fingerprint === expected
    ? {
        fits: true,
        words: `${whose} key. It has the fingerprint that you gave.`,
      }
    : {
        fits: true,
        words: `NOT ${whose} key. You gave ${expected}. So this message proves nothing.`,
      }
}

function timeOf(seconds) {
  const time = new Date(seconds * 1000)
  return Number.isNaN(time.getTime()) ? "no time" : time.toISOString()
}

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
    return String(text)
  }
}

function open(keyFile, messageFile, expected) {
  if (expected !== undefined && !/^[\w-]{43}$/.test(expected)) {
    throw new Problem(
      "The last word isn't a fingerprint. One has 43 letters, digits, hyphens and underscores, and small and large letters differ.",
    )
  }

  const privateKey = readKey(keyFile)
  const row = readRow(messageFile)
  const signed = unlock(row.message, privateKey)
  const key = orSay("The key that stands beside it isn't one.", () =>
    createPublicKey({ key: row.checked_with, format: "jwk" }),
  )
  const [header, claims] = orSay(
    "What was locked isn't a signed message.",
    () => {
      const parts = signed.split(".")
      const both = parts.slice(0, 2).map(jsonOf)
      if (
        parts.length !== 3 ||
        !both.every((one) => one?.constructor === Object)
      ) {
        throw new Error()
      }

      return both
    },
  )
  const problems = problemsIn(row, signed, header, claims, key)
  const fingerprint = fingerprintOf(key)
  const whose = compare(row.kind, fingerprint, expected)
  console.log(`From:       ${field(claims.iss)}
To:         ${field(claims.aud)}
Written:    ${timeOf(claims.iat)}, counted until ${timeOf(claims.exp)}
Kind:       ${field(row.kind)}
Number:     ${field(claims.jti)}
Answers:    ${field(claims.in_reply_to ?? "nothing")}
Signed by:  ${fingerprint}
Whose key:  ${whose.words}
Signature:  ${problems.length === 0 ? "fits" : problems.join(" ")}
This stands only in the row, and nobody has signed it:
Kept:       ${field(row.kept_at)}
Payment:    ${field(row.payment_id ?? "not known")}
Reported:   ${field(row.report ?? "no")}

${marked(readable(claims.message))}

The signed message, as it came:
${marked(shown(signed))}`)
  return problems.length === 0 && whose.fits
}

/** Says what a key is called, also one that only locks. */
function name(file) {
  const pem = readFileSync(file, "utf8")
  const key = pem.includes("ENCRYPTED")
    ? readKey(file)
    : orSay("There is no key and no certificate in this file.", () =>
        createPublicKey(pem),
      )
  console.log(fingerprintOf(key))
  return true
}

const [first, ...others] = process.argv.slice(2)
if (first === undefined || others.length > 2) {
  console.error(`Usage: ${USAGE}`)
  process.exitCode = 1
} else {
  try {
    process.exitCode = (
      others.length === 0 ? name(first) : open(first, ...others)
    )
      ? 0
      : 1
  } catch (error) {
    // What Node says can quote the file, so it is no safer than the message.
    console.error(
      `It can't be opened. ${error instanceof Problem ? error.message : cut(shown(error.message), 200)}`,
    )
    process.exitCode = 1
  }
}
