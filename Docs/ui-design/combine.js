// Builds proposal.html from parts/*.html: node docs/ui-design/combine.js
// Every .dm-frame is shown twice, light and dark, side by side when they fit.
const fs = require('fs'), path = require('path');
const dir = __dirname;
const css = fs.readFileSync(path.join(dir, 'css/stewmac.css'), 'utf8');
const darkBlock = css.match(/:root\[data-theme="dark"\]\s*\{([\s\S]*?)\n\}/);
if (!darkBlock) throw new Error('dark block not found in stewmac.css');
const order = ['logs', 'tune', 'tc', 'settings', 'dialogs'];
const names = { logs: 'Logs tab', tune: 'Tune tab', tc: 'TC tab', settings: 'Settings and Logger WiFi', dialogs: 'Dialogs and messages' };
const parts = order.filter(j => fs.existsSync(path.join(dir, 'parts', j + '.html')));
const body = parts.map(j => fs.readFileSync(path.join(dir, 'parts', j + '.html'), 'utf8')).join('\n\n');
const befores = fs.existsSync(path.join(dir, 'before')) ? fs.readdirSync(path.join(dir, 'before')).filter(f => f.endsWith('.png')) : [];
const page = `<!doctype html>
<html lang="en" data-theme="light">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>DragOverlay redesign</title>
<link rel="stylesheet" href="css/stewmac.css">
<link rel="stylesheet" href="css/components.css">
<style>
  .dm-dark {${darkBlock[1]}
  }
  .dm-dark { color: var(--text-primary); background: var(--page-background); }
  .sm-main { max-width: none; }
  .dm-pair { display: flex; flex-wrap: wrap; gap: 24px; align-items: flex-start; margin: 8px 0 32px; }
  .dm-side { padding: 12px; border-radius: 6px; border: 1px solid var(--divider); background: var(--page-background); }
  .dm-side > .dm-label { font-size: 12px; color: var(--text-secondary); margin: 0 0 8px; }
  .dm-nav a { margin-right: 16px; }
  .dm-before img { max-width: 1280px; width: 100%; border: 1px solid var(--divider); border-radius: 6px; }
  .dm-section { margin-top: 48px; }
</style>
</head>
<body class="sm-page">
<main class="sm-main">
<h1>DragOverlay redesign</h1>
<p class="sm-lede">Every DragOverlay window on the Stew Mac design system, light and dark. A picture to agree before any code changes.</p>
<p class="dm-nav">${parts.map(j => `<a href="#${j}">${names[j]}</a>`).join('')}</p>
${befores.length ? `<section class="dm-before"><h2>Before</h2>${befores.map(f => `<h3>${f.replace(/\.png$/, '').replace(/-/g, ' ')}</h3><img src="before/${f}" alt="Current DragOverlay ${f.replace(/\.png$/, '')}">`).join('\n')}</section>` : ''}
${body}
</main>
<script>
document.querySelectorAll('.dm-frame').forEach(f => {
  const pair = document.createElement('div'); pair.className = 'dm-pair';
  f.parentNode.insertBefore(pair, f);
  const light = document.createElement('div'); light.className = 'dm-side';
  light.innerHTML = '<p class="dm-label">Light</p>'; light.appendChild(f);
  const dark = document.createElement('div'); dark.className = 'dm-side dm-dark';
  dark.innerHTML = '<p class="dm-label">Dark</p>'; dark.appendChild(f.cloneNode(true));
  pair.appendChild(light); pair.appendChild(dark);
});
// Checking modes, used by the render script: ?from=A&to=B shows only those
// pairs; ?check=1 lists any text cut off inside a window.
const q = new URLSearchParams(location.search);
if (q.has('from')) {
  const a = +q.get('from'), b = +q.get('to');
  document.querySelectorAll('.dm-before, .dm-nav, h1, .sm-lede, .dm-section > h3, .dm-section > p, .dm-section > ul, .dm-section > h2').forEach(e => e.style.display = 'none');
  document.querySelectorAll('.dm-pair').forEach((p, i) => { if (i < a || i > b) p.style.display = 'none'; });
}
if (q.has('light')) document.querySelectorAll('.dm-side.dm-dark').forEach(e => e.style.display = 'none');
if (q.has('check')) {
  const out = [];
  document.querySelectorAll('.dm-pair').forEach((p, i) => {
    p.querySelectorAll('.sm-window *').forEach(e => {
      if (!e.children.length && e.textContent.trim() && (e.scrollWidth > e.clientWidth + 1 || e.scrollHeight > e.clientHeight + 1)) {
        const cs = getComputedStyle(e);
        if (cs.overflow !== 'visible' || cs.textOverflow === 'ellipsis' || cs.whiteSpace === 'nowrap') out.push(i + ': ' + e.textContent.trim().slice(0, 50));
      }
    });
    p.querySelectorAll('.sm-window').forEach(w => { if (w.scrollWidth > w.clientWidth + 1) out.push(i + ': window wider than its box'); if (w.offsetWidth > 1282) out.push(i + ': window ' + w.offsetWidth + ' wide'); if (w.offsetHeight > 674) out.push(i + ': window ' + w.offsetHeight + ' tall'); });
  });
  const pre = document.createElement('pre'); pre.id = 'check'; pre.textContent = 'PAIRS ' + document.querySelectorAll('.dm-pair').length + '\\n' + (out.length ? out.join('\\n') : 'NO CUT-OFF TEXT');
  document.body.appendChild(pre);
}
</script>
</body>
</html>
`;
fs.writeFileSync(path.join(dir, 'proposal.html'), page);
console.log('proposal.html built from: ' + parts.join(', '));
