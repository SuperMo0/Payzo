/** Whether this is the app that somebody added to their phone or computer, and not a browser's tab. */
export const isInstalled = () =>
  window.matchMedia("(display-mode: standalone)").matches ||
  (navigator as { standalone?: boolean }).standalone === true
