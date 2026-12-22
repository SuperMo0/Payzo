/*
 * The Payzo logo: زو, the last two letters of بايزو. Two people, and the dot that goes from one to the
 * other. Every flat picture of it is made from these shapes: `Wordmark`, the app's icons and the files in
 * docs/brand. After a change, run `pnpm brand` in web/. `LogoObject` shows it in 3D, and is made apart
 * from this: see docs/brand/new-look/build-the-mix.md.
 *
 * `ink` is the letters, and `dot` the dot, which has a colour of its own. Each path of `ink` is drawn as an
 * element of its own: they touch each other, and a shape inside another one is a hole (`fill-rule: evenodd`).
 */

export type Drawing = {
  width: number
  height: number
  ink: string[]
  dot?: string
}

export const mark: Drawing = {
  width: 100,
  height: 100,
  ink: [
    // و, the other person
    "M25 0A25 25 0 0 0 25 50H31.2A31 31 0 0 1 6.9 80.2Q0 81.2 0 87.5V93Q0 99.8 7 99.5A50 50 0 0 0 50 50V25A25 25 0 0 0 25 0ZM25 13A12 12 0 1 1 25 37A12 12 0 0 1 25 13Z",
    // ز without its dot, me
    "M87.5 48H94Q100.2 48 99.7 55A50 50 0 0 1 63.3 98Q56 99.9 56 93V87Q56 81.7 61.7 79A31 31 0 0 0 80.7 54.5Q81.5 48 87.5 48Z",
  ],
  dot: "M64.5 22A17 17 0 1 1 98.5 22A17 17 0 1 1 64.5 22Z",
}

/** The name in both scripts. English has no dot of its own. */
export const wordmarks: Record<"ar" | "en", Drawing & { name: string }> = {
  ar: {
    name: "بايزو",
    width: 274,
    height: 124,
    ink: [
      // با and its dot
      "M260 32H268Q274 32 274 38V50A30 30 0 0 1 244 80H216A24 24 0 0 1 192 56V12Q192 6 198 6H206Q212 6 212 12V54A6 6 0 0 0 218 60H242A12 12 0 0 0 254 48V38Q254 32 260 32Z",
      "M221 105A12 12 0 1 1 245 105A12 12 0 1 1 221 105Z",
      // ي and its dots
      "M162 32H170Q176 32 176 38V50A30 30 0 0 1 146 80H128Q122 80 122 74V66Q122 60 128 60H144A12 12 0 0 0 156 48V38Q156 32 162 32Z",
      "M154 105A12 12 0 1 1 178 105A12 12 0 1 1 154 105Z",
      "M126 105A12 12 0 1 1 150 105A12 12 0 1 1 126 105Z",
      // ز
      "M114 40H122Q128 40 128 46V62A56 56 0 0 1 78.5 117.6Q72 118 72 112V104Q72 98.8 77.5 97.6A36 36 0 0 0 108 62V46Q108 40 114 40Z",
      // و
      "M30 24A29 29 0 0 0 30 82H37A36 36 0 0 1 8.5 97.6Q3 98.3 3 104V112Q3 118.2 9.5 117.6A56 56 0 0 0 59 62V53A29 29 0 0 0 30 24ZM30 41A12 12 0 1 1 30 65A12 12 0 0 1 30 41Z",
    ],
    dot: "M103.5 16A13.5 13.5 0 1 1 130.5 16A13.5 13.5 0 1 1 103.5 16Z",
  },
  en: {
    name: "Payzo",
    width: 310,
    height: 124,
    ink: [
      "M0 12Q0 6 6 6H34A27 27 0 0 1 34 60H20V76Q20 82 14 82H6Q0 82 0 76ZM20 24V42H33A9 9 0 0 0 33 24Z",
      "M96 26H118Q124 26 124 32V76Q124 82 118 82H96A28 28 0 0 1 96 26ZM96 44.5A9.5 9.5 0 0 0 96 63.5H104V54A9.5 9.5 0 0 0 96 44.5Z",
      "M138 26H146Q152 26 152 32V50A12 12 0 0 0 164 62H172V32Q172 26 178 26H186Q192 26 192 32V68A42 42 0 0 1 150 110H147Q141 110 141 104V96Q141 90 147 90H150A22 22 0 0 0 170.5 82H164A32 32 0 0 1 132 50V32Q132 26 138 26Z",
      "M206 26H240Q246 26 246 32V41Q246 44 244 46L226 62H240Q246 62 246 68V76Q246 82 240 82H206Q200 82 200 76V67Q200 64 202 62L220 46H206Q200 46 200 40V32Q200 26 206 26Z",
      "M280 26A28 28 0 1 1 279.9 26ZM280 42A12 12 0 1 0 280.1 42Z",
    ],
  },
}
