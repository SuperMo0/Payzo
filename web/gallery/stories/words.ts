import { useLook } from "@payzo/ui/lib/look"

/** The example words of a story, in the language chosen at the top of the gallery. */
export const useWords = <Words>(words: { ar: Words; en: Words }) =>
  words[useLook(({ language }) => language)]
