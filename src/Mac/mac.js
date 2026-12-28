// Adattamenti dell'interfaccia per macOS
(() => {
  const outside = url => {
    const u = new URL(url, location.href);
    if (!/^https?:$/.test(u.protocol) || u.origin === location.origin) return false;
    fetch('/open', { method: 'POST', body: u.href });
    return true;
  };
  // i collegamenti esterni si aprono nel browser del Mac
  const open = window.open.bind(window);
  window.open = (url, ...rest) => (url && outside(url) ? null : open(url, ...rest));
  document.addEventListener('click', e => {
    const a = e.target.closest && e.target.closest('a[href]');
    if (a && !a.download && outside(a.href)) e.preventDefault();
  }, true);
  // voci che su Mac non esistono o hanno un altro nome
  const fix = () => {
    document.querySelectorAll('option[value="omnirig"]').forEach(o => o.remove());
    document.querySelectorAll('label.chk').forEach(l => {
      if (l.textContent.includes('vicino all\'orologio') || l.textContent.includes('near the clock')) l.style.display = 'none';
    });
    document.querySelectorAll('.hint').forEach(el => {
      if (el.childElementCount === 0 && el.textContent.includes('DPAPI')) el.textContent = 'Password e chiavi vengono cifrate con una chiave del Portachiavi del Mac e non sono mai mostrate.';
    });
  };
  document.addEventListener('DOMContentLoaded', () => {
    fix();
    new MutationObserver(fix).observe(document.body, { childList: true, subtree: true });
  });
})();
