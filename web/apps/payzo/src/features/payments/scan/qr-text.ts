import { scanCodeRequestCodeMax } from "@/shared/api/generated/model"

/** What stands in every code of Payzo, and in no other. The server writes it: `QrCodeText.cs`. */
const PAYZO = "7efcdaee36324305b71a3990ab027820"

/**
 * Whether a text says that it is a code of Payzo, and isn't longer than any code can be. Only then the server gets it, which looks at
 * everything else. Any other code is nobody's business: one for a Wi-Fi network has its password in it.
 *
 * It isn't a Zod schema, because nothing here is read out of the text, and the rule for a length would go into the first file that
 * everybody downloads.
 */
export const saysPayzo = (text: string) =>
  text.length <= scanCodeRequestCodeMax || text.includes(PAYZO)
