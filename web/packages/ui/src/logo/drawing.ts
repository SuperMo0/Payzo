/*
 * The Payzo logo. Every picture of it is made from these shapes: the `Mark` and `Wordmark`
 * components, the app's icons and the files in docs/brand. After a change, run `pnpm brand` in web/.
 *
 * Lines are four units thick, in the mark's arcs and in both scripts, and their ends are round. A shape
 * inside another one is a hole (`fill-rule: evenodd`).
 */

export type Drawing = { width: number; height: number; path: string }

/** A lowercase p. Its bowl carries two arcs, like a signal that leaves a phone. */
export const mark: Drawing = {
  width: 32,
  height: 32,
  path: [
    // the letter
    "M4 13A12 12 0 1 1 16 25H14A2 2 0 0 0 12 27A4 4 0 0 1 4 27Z",
    // the two arcs
    "M13.66 7.34A8 8 0 0 1 13.66 18.66A2 2 0 0 1 10.83 15.83A4 4 0 0 0 10.83 10.17A2 2 0 0 1 13.66 7.34Z",
    "M20.92 4.97A12 12 0 0 1 20.92 21.03A2 2 0 0 1 17.95 18.35A8 8 0 0 0 17.95 7.65A2 2 0 0 1 20.92 4.97Z",
  ].join(""),
}

/** The name in both scripts. Both stand on the line 20 units from the top. */
export const wordmarks = {
  ar: {
    name: "بايزو",
    width: 56.2,
    height: 28,
    path: [
      // و
      "M0.7 14A6.5 6.5 0 0 1 13.7 14V17.4A8.6 8.6 0 0 1 1.06 24.99A2 2 0 0 1 2.94 21.46A4.6 4.6 0 0 0 8.64 20.34A6.5 6.5 0 0 1 0.7 14Z",
      "M7.2 11.5A2.5 2.5 0 1 0 7.2 16.5A2.5 2.5 0 1 0 7.2 11.5Z",
      // يز
      "M19.98 11.9A2 2 0 0 1 23.02 9.3L25.4 12.09A8.8 8.8 0 0 1 27.31 16H31.7A2 2 0 0 0 33.7 14V10A2 2 0 0 1 37.7 10V14A6 6 0 0 1 31.7 20H27.22A8.8 8.8 0 0 1 14.98 25.78A2 2 0 0 1 16.67 22.15A4.8 4.8 0 0 0 22.35 14.69Z",
      // their dots
      "M21.4 1.8A2.5 2.5 0 1 0 21.4 6.8A2.5 2.5 0 1 0 21.4 1.8Z",
      "M30.5 22.1A2.5 2.5 0 1 0 30.5 27.1A2.5 2.5 0 1 0 30.5 22.1Z",
      "M36.7 22.1A2.5 2.5 0 1 0 36.7 27.1A2.5 2.5 0 1 0 36.7 22.1Z",
      // با
      "M40.4 3A2 2 0 0 1 44.4 3V14A2 2 0 0 0 46.4 16H50.2A2 2 0 0 0 52.2 14V10A2 2 0 0 1 56.2 10V14A6 6 0 0 1 50.2 20H46.4A6 6 0 0 1 40.4 14Z",
      // its dot
      "M50.6 22.1A2.5 2.5 0 1 0 50.6 27.1A2.5 2.5 0 1 0 50.6 22.1Z",
    ].join(""),
  },
  en: {
    name: "Payzo",
    width: 76.3,
    height: 28,
    path: [
      // p
      "M0 13A7 7 0 1 1 4 19.32V24A2 2 0 0 1 0 24Z",
      "M7 10A3 3 0 1 0 7 16A3 3 0 1 0 7 10Z",
      // a
      "M30 13V18A2 2 0 0 1 28 20H23A7 7 0 1 1 30 13Z",
      "M23 10A3 3 0 1 0 23 16A3 3 0 1 0 23 10Z",
      // y
      "M32.06 8.78A2 2 0 0 1 35.74 7.22L39.1 15.12L42.46 7.22A2 2 0 0 1 46.14 8.78L39.34 24.78A2 2 0 0 1 35.66 23.22L36.93 20.24Z",
      // z
      "M50.1 10A2 2 0 0 1 50.1 6H59.3A2 2 0 0 1 60.77 9.35L54.66 16H59.5A2 2 0 0 1 59.5 20H50.1A2 2 0 0 1 48.63 16.65L54.74 10Z",
      // o
      "M69.3 6A7 7 0 1 1 69.3 20A7 7 0 1 1 69.3 6Z",
      "M69.3 10A3 3 0 1 0 69.3 16A3 3 0 1 0 69.3 10Z",
    ].join(""),
  },
} satisfies Record<string, Drawing & { name: string }>
