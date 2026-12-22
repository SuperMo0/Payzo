let linked = false

/** An account has just been linked. Home says so once. */
export const tellLinked = () => {
  linked = true
}

export function takeNews() {
  const isNew = linked
  linked = false
  return isNew
}
