// Checks one mock-up fragment: node docs/ui-design/check-part.js JOB
const fs = require('fs'), path = require('path');
const job = process.argv[2]; if (!job) { console.log('usage: node check-part.js JOB'); process.exit(2); }
const dir = __dirname, file = path.join(dir, 'parts', job + '.html');
const errs = [];
if (!fs.existsSync(file)) { console.log('MISSING ' + file); process.exit(1); }
const html = fs.readFileSync(file, 'utf8');
const css = fs.readFileSync(path.join(dir, 'css/stewmac.css'), 'utf8') + fs.readFileSync(path.join(dir, 'css/components.css'), 'utf8');
const lineOf = i => html.slice(0, i).split('\n').length;
// em dashes
let m; const em = /—|&mdash;/g; while ((m = em.exec(html))) errs.push(`line ${lineOf(m.index)}: em dash`);
// tag balance
const voids = new Set(['br','img','input','hr','meta','link','source','col','wbr','path','line','rect','circle','polyline','polygon','ellipse','stop','use']);
const stack = []; const tagRe = /<(\/?)([a-zA-Z][a-zA-Z0-9-]*)([^>]*?)(\/?)>/g;
const noComments = html.replace(/<!--[\s\S]*?-->/g, m => ' '.repeat(m.length)).replace(/<style[\s\S]*?<\/style>/g, m => '<style>' + ' '.repeat(m.length - 15) + '</style>');
while ((m = tagRe.exec(noComments))) {
  const [, close, name0, , self] = m; const name = name0.toLowerCase();
  if (self || (voids.has(name) && !close)) continue;
  if (voids.has(name) && close) continue;
  if (!close) stack.push([name, m.index]);
  else { const top = stack.pop(); if (!top || top[0] !== name) { errs.push(`line ${lineOf(m.index)}: </${name}> does not match ${top ? '<' + top[0] + '> from line ' + lineOf(top[1]) : 'nothing'}`); if (top) stack.push(top); } }
}
stack.forEach(([n, i]) => errs.push(`line ${lineOf(i)}: <${n}> never closed`));
// section wrapper
if (!new RegExp(`<section[^>]*class="dm-section"[^>]*id="${job}"|<section[^>]*id="${job}"[^>]*class="dm-section"`).test(html)) errs.push(`missing <section class="dm-section" id="${job}">`);
if (/<(html|head|body)[\s>]/i.test(html)) errs.push('fragment must not contain html, head or body');
if (/data-theme/.test(html)) errs.push('do not use data-theme; the combine step makes the dark copy');
if (!/class="dm-frame"/.test(html)) errs.push('no dm-frame found');
// classes
const local = (html.match(/<style[\s\S]*?<\/style>/g) || []).join('\n');
const known = new Set([...(css + local).matchAll(/\.([a-zA-Z_][a-zA-Z0-9_-]*)/g)].map(x => x[1]));
['dm-section','dm-frame','dm-pair','on','right','small','primary','tool','dense'].forEach(k => known.add(k));
for (const cm of html.matchAll(/class="([^"]*)"/g)) for (const c of cm[1].split(/\s+/).filter(Boolean)) if (!known.has(c)) errs.push(`line ${lineOf(cm.index)}: class "${c}" is not in components.css or this section's <style>`);
// variables
const vars = new Set([...css.matchAll(/(--[a-z0-9-]+)\s*:/g)].map(x => x[1]));
for (const vm of html.matchAll(/var\((--[a-z0-9-]+)/g)) if (!vars.has(vm[1])) errs.push(`line ${lineOf(vm.index)}: variable ${vm[1]} does not exist`);
// hard-coded colours
const colRe = /#[0-9a-fA-F]{3,8}\b(?![^<]*?<\/a>)|rgba?\(|hsla?\(/g;
for (const cm of html.matchAll(colRe)) { const ctx = html.slice(Math.max(0, cm.index - 6), cm.index); if (/&$/.test(ctx) || /href="$/.test(ctx)) continue; if (/^#[0-9]+;?/.test(html.slice(cm.index, cm.index + 8)) && /&$/.test(html.slice(cm.index - 1, cm.index))) continue; errs.push(`line ${lineOf(cm.index)}: hard-coded colour ${cm[0]}`); }
for (const fm of html.matchAll(/(fill|stroke)="(?!none|var\(|currentColor|url\()([^"]+)"/g)) errs.push(`line ${lineOf(fm.index)}: ${fm[1]}="${fm[2]}" must use a CSS variable`);
if (errs.length) { console.log(errs.slice(0, 60).join('\n')); console.log(`${errs.length} problem(s)`); process.exit(1); }
console.log('OK'); 
