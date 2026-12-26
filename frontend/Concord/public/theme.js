// Loaded before the app, so the page never flashes in the wrong theme.
(function () {
  var root = document.documentElement
  var theme = null
  var fontSize = null

  try {
    theme = localStorage.getItem('concord.theme')
    fontSize = localStorage.getItem('concord.fontSize')
  } catch {
    // Storage is blocked, so the defaults below apply.
  }

  if (theme !== 'dark' && theme !== 'light') {
    theme =
      window.matchMedia && window.matchMedia('(prefers-color-scheme: light)').matches
        ? 'light'
        : 'dark'
  }
  root.setAttribute('data-theme', theme)

  if (['small', 'default', 'large', 'xl'].indexOf(fontSize) === -1) fontSize = 'default'
  root.setAttribute('data-font-size', fontSize)
})()
