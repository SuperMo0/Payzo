import type { EmailCodeState } from "@/shared/api/generated/model"

/** Whether somebody can type the code that went to a new address. The email can be there before the server says so. */
export const codeCounts = (code: EmailCodeState | undefined) =>
  code === "onItsWay" || code === "sent"
