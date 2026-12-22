import { create } from "zustand"

/**
 * Whether the money is only for trying things out. The server says so together with who is signed in. Until
 * it has, the app says "test money", because the other mistake would be worse.
 */
export const useMoney = create<{ isTest: boolean }>()(() => ({ isTest: true }))
