/** What the worker in `code-reader.ts` answers: first that it is ready, with no texts, and then once for each picture. */
export type ReaderAnswer = { texts: string[] } | { failed: string }
