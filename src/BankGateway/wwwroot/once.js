// A form is sent once. A second tap while the answer is on its way would open another account, or use up the request
// to link one, and the person would see an error although everything worked.
document.addEventListener("submit", (event) => {
  if (event.target.dataset.sent) event.preventDefault()
  event.target.dataset.sent = "yes"
})

// Whoever comes back with the browser's own button can send it again.
addEventListener("pageshow", ({ persisted }) => {
  if (persisted) for (const form of document.forms) delete form.dataset.sent
})
