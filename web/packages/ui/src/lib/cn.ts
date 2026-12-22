import { createCn } from "cn/engine"
import tables from "virtual:cn-tables"

/**
 * Joins class names, and the last of two that contradict each other wins. `classTables` in vite.ts makes the
 * tables: only for the classes we use, and with our own names, such as `rounded-panel`.
 */
export const cn = createCn(tables)
