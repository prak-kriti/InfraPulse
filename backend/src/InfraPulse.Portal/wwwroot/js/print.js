// Inline handlers are blocked by the portal CSP (script-src 'self'), so print buttons are wired here.
document.querySelectorAll('[data-print]').forEach(function (b) {
  b.addEventListener('click', function () { window.print(); });
});
