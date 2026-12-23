/** Somebody has told their phone that they want as little movement as possible. Everything then lies in its last place. */
export const wantsLessMotion = () =>
  matchMedia("(prefers-reduced-motion: reduce)").matches
