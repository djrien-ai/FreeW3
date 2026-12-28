// Zoekt de tekst op een pagina en zet de vertaling op dezelfde plaats. Draait afgeschermd: de site kan er niet bij.
(() => {
  if (globalThis.fw3) return;
  const SKIP = new Set(['SCRIPT', 'STYLE', 'NOSCRIPT', 'TEMPLATE', 'TEXTAREA', 'SELECT', 'CODE', 'PRE', 'KBD', 'SAMP', 'VAR', 'SVG', 'MATH', 'CANVAS', 'IFRAME', 'OBJECT', 'EMBED', 'VIDEO', 'AUDIO', 'IMG', 'PICTURE', 'INPUT', 'BR', 'HR', 'WBR']);
  const units = new Map(), originals = new Map(), written = new WeakMap(), tries = new WeakMap(), known = new WeakMap();
  let next = 1, watcher = null, live = true;
  const roots = new Set();

  const letters = text => /\p{L}/u.test(text);
  const skipped = el => SKIP.has(el.tagName.toUpperCase()) || el.isContentEditable || el.getAttribute('translate') === 'no' || el.classList.contains('notranslate');
  const inline = el => { const d = getComputedStyle(el).display; return d === 'inline' || d === 'contents' || d === 'none' && el.tagName !== 'DIV'; };
  // Mag dit element mee in een zin? Dan mag er ook binnenin geen blok staan.
  const fits = el => skipped(el) ? inline(el) || el.tagName === 'BR' : inline(el) && !el.shadowRoot && [...el.children].every(fits);

  function names(el) {
    if (el.getAttribute('translate') === 'no' || el.classList.contains('notranslate')) return;
    for (const name of ['title', 'placeholder']) {
      const value = el.getAttribute(name);
      if (value && letters(value) && written.get(el)?.[name] !== value) add({ el, name, value });
    }
  }

  function visit(el) {
    if (el.nodeType === 1) names(el);
    if (el.nodeType === 1 && skipped(el)) return;
    if (el.shadowRoot) { watch(el.shadowRoot); visit(el.shadowRoot); }
    let run = [];
    const flush = () => {
      if (run.some(n => n.nodeType === 3 && letters(n.data))) {
        if (run.some(fresh)) add({ el, nodes: run });
        for (const n of run) if (n.nodeType === 1) for (const field of [n, ...n.querySelectorAll('input, textarea, [title]')]) names(field);
      }
      else for (const n of run) if (n.nodeType === 1) visit(n);
      run = [];
    };
    for (const node of [...el.childNodes]) {
      if (node.nodeType === 3 || node.nodeType === 1 && fits(node)) run.push(node);
      else if (node.nodeType === 1) { flush(); visit(node); }
    }
    flush();
  }
  // Staat er nog iets in dat wij niet zelf schreven?
  const fresh = node => node.nodeType === 3 ? letters(node.data) && written.get(node) !== node.data : node.nodeType === 1 && !skipped(node) && [...node.childNodes].some(fresh);

  function add(unit) {
    const what = unit.name ?? 'tekst', at = unit.name ? unit.el : unit.nodes[0];
    const keys = known.get(at) ?? known.set(at, {}).get(at), old = units.get(keys[what]);
    if (old && !old.busy) return void Object.assign(old, unit);
    units.set(keys[what] = next++, unit);
  }

  const escape = text => text.replace(/\s+/g, ' ').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  function encode(unit) {
    if (unit.name) return escape(unit.value);
    unit.parts = [];
    const write = node => {
      if (node.nodeType === 3) return escape(node.data);
      if (node.nodeType !== 1) return '';
      const n = unit.parts.push(node);
      return `<i data-n="${n}">${skipped(node) ? '' : [...node.childNodes].map(write).join('')}</i>`;
    };
    const html = unit.nodes.map(write).join('');
    [unit.before, unit.after] = [/^ /.test(html), / $/.test(html)];
    return html.trim();
  }

  const NAMES = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: '\u00a0' };
  const plain = text => text.replace(/&(#x?[0-9a-f]+|\w+);/gi, (all, name) => name[0] === '#' ? String.fromCodePoint(Math.min(0x10ffff, name[1] === 'x' ? parseInt(name.slice(2), 16) : +name.slice(1)) || 0xfffd) : NAMES[name] ?? all);
  // Alleen onze eigen merktekens tellen. Wat een vertaler er ook van maakt, het blijft tekst en wordt nooit opmaak.
  function decode(html, unit) {
    const top = { list: [] }, stack = [top], used = new Set();
    for (const [token] of html.matchAll(/<\/i\s*>|<[^>]*>|[^<]+|</g)) {
      const here = stack[stack.length - 1];
      if (/^<\/i/.test(token)) { if (stack.length > 1) stack.pop(); }
      else if (/^<i\b/.test(token)) {
        const el = unit.parts[parseInt(/data-n\s*=\s*\D?(\d+)/.exec(token)?.[1]) - 1];
        const parent = here.el ?? unit.el;
        // Elk element blijft onder zijn eigen ouder; anders telt alleen de tekst.
        if (el && !used.has(el) && el.parentNode === parent) { used.add(el); const item = { el, list: [] }; here.list.push(item); stack.push(item); }
        else stack.push(here);
      } else if (!token.startsWith('<') || token === '<') here.list.push(plain(token));
    }
    return top.list;
  }

  function remember(parent, nodes) {
    if (!originals.has(parent)) originals.set(parent, new Map());
    const texts = originals.get(parent);
    for (const n of nodes) if (n.nodeType === 3 && (!texts.has(n) || written.get(n) !== n.data)) texts.set(n, n.data);
    if (!texts.order) texts.order = [...parent.childNodes];
  }

  // Hergebruikt de bestaande stukken tekst: scripts van de site houden daar soms verwijzingen naar bij.
  function place(parent, nodes, list) {
    remember(parent, nodes);
    const texts = nodes.filter(n => n.nodeType === 3), rest = new Set(nodes);
    const end = nodes[nodes.length - 1].nextSibling;
    const wanted = [];
    for (const item of list) {
      if (typeof item !== 'string') { wanted.push(item.el); rest.delete(item.el); if (!skipped(item.el)) place(item.el, [...item.el.childNodes], item.list); continue; }
      const last = wanted[wanted.length - 1];
      if (last?.nodeType === 3) { last.data += item; written.set(last, last.data); continue; }
      let node = texts.shift();
      if (!node) { node = document.createTextNode(''); originals.get(parent).set(node, null); }
      rest.delete(node);
      node.data = item;
      written.set(node, item);
      wanted.push(node);
    }
    for (const node of rest) { if (node.nodeType === 3) { node.data = ''; written.set(node, ''); } wanted.push(node); }
    let at = end;
    for (const node of wanted.reverse()) { if (node.nextSibling !== at || node.parentNode !== parent) parent.insertBefore(node, at); at = node; }
  }

  function watch(root) {
    if (!watcher || roots.has(root)) return;
    roots.add(root);
    watcher.observe(root, { childList: true, characterData: true, subtree: true });
  }

  // live: ook wat er later bij komt. Voor een dienst op het internet niet: die krijgt enkel de tekst van het moment waarop je klikte.
  function start(follow = true) {
    live = follow;
    if (live) watcher ??= new MutationObserver(records => {
      const where = new Set(records.map(r => r.type === 'characterData' ? r.target.parentNode : r.target));
      for (let el of where) {
        if (!el?.isConnected) continue;
        if (el.nodeType === 1 && el.closest('[translate=no], .notranslate, pre, code, [contenteditable]')) continue;
        while (el.nodeType === 1 && el !== document.body && fits(el) && el.parentElement) el = el.parentElement; // Tot de hele zin.
        const times = (tries.get(el) ?? 0) + 1;
        if (times > 60) continue; // Een teller of klok: daar blijven we niet achteraan lopen.
        tries.set(el, times);
        visit(el);
      }
    });
    watch(document.documentElement);
    if (document.title && letters(document.title)) add({ el: document.documentElement, name: '#titel', value: document.title });
    if (document.body) visit(document.body);
    if (!live) for (const unit of units.values()) unit.fixed = encode(unit);
  }

  // Alleen de tekst, zonder onze eigen merktekens. Komt nooit als HTML in de pagina.
  const bare = text => text.split('<').map((part, i) => i ? part.slice(part.indexOf('>') + 1) : part).join('');

  const distance = unit => { const box = unit.el.getBoundingClientRect?.() ?? unit.el.host.getBoundingClientRect(); return box.width === 0 ? 1e7 : box.bottom < 0 ? 1e5 - box.bottom : Math.max(0, box.top - innerHeight); };

  function take(most, size) {
    const list = [];
    for (const [key, unit] of units) if (!unit.busy) { if (!unit.el.isConnected || unit.nodes?.some(n => n.parentNode !== unit.el)) units.delete(key); else list.push([distance(unit), key, unit]); }
    list.sort((a, b) => a[0] - b[0] || a[1] - b[1]);
    const out = [];
    let total = 0;
    for (const [, key, unit] of list) {
      const html = encode(unit);
      if (unit.fixed !== undefined && html !== unit.fixed) { units.delete(key); continue; } // Intussen iets anders.
      if (!letters(bare(html)) || html.length > 20000) { units.delete(key); continue; }
      if (out.length === most || out.length > 0 && total + html.length > size) break;
      total += html.length;
      unit.busy = true;
      unit.sent = html;
      out.push({ k: key, h: html });
    }
    return JSON.stringify({ units: out, left: units.size - out.length });
  }

  function put(answers) {
    for (const { k, h } of answers) {
      const unit = units.get(k);
      units.delete(k);
      if (!unit || !unit.el.isConnected) continue;
      if (unit.name) {
        const text = plain(bare(h));
        const saved = originals.get(unit.el) ?? originals.set(unit.el, new Map()).get(unit.el);
        saved.names ??= {};
        if (unit.name === '#titel') { saved.names['#titel'] ??= unit.value; document.title = text; }
        else if (unit.el.getAttribute(unit.name) === unit.value) { saved.names[unit.name] ??= unit.value; unit.el.setAttribute(unit.name, text); written.set(unit.el, { ...written.get(unit.el), [unit.name]: text }); }
        continue;
      }
      // Intussen veranderd door de site zelf: dan opnieuw, met de nieuwe tekst.
      if (unit.nodes.some(n => n.parentNode !== unit.el) || encode(unit) !== unit.sent) { if (live) visit(unit.el); continue; }
      const list = decode(h, unit);
      if (unit.before) if (typeof list[0] === 'string') list[0] = ' ' + list[0].trimStart(); else list.unshift(' ');
      if (unit.after) if (typeof list[list.length - 1] === 'string') list[list.length - 1] = list[list.length - 1].trimEnd() + ' '; else list.push(' ');
      place(unit.el, unit.nodes, list);
    }
    watcher?.takeRecords(); // Onze eigen wijzigingen tellen niet.
  }

  function restore() {
    watcher?.disconnect();
    watcher = null;
    roots.clear();
    units.clear();
    for (const [parent, texts] of [...originals].reverse()) {
      for (const [name, value] of Object.entries(texts.names ?? {})) name === '#titel' ? document.title = value : parent.setAttribute(name, value);
      for (const [node, data] of texts) if (data === null) node.remove(); else if (written.get(node) === node.data) node.data = data;
      let at = null;
      for (const node of (texts.order ?? []).reverse()) if (node.parentNode === parent) { if (at && node.nextSibling !== at) parent.insertBefore(node, at); at = node; }
    }
    originals.clear();
  }

  // Een stuk leesbare tekst om de taal te herkennen, en of er iets op staat dat beter hier blijft.
  function about() {
    let text = '';
    const walk = document.createTreeWalker(document.body ?? document.documentElement, NodeFilter.SHOW_TEXT);
    for (let n; text.length < 6000 && (n = walk.nextNode());) if (n.parentElement && !SKIP.has(n.parentElement.tagName.toUpperCase()) && letters(n.data)) text += n.data.trim() + ' ';
    return JSON.stringify({ lang: document.documentElement.lang || '', text: text.slice(0, 6000), secret: !!document.querySelector('input[type=password], input[autocomplete*="cc-"], input[autocomplete="one-time-code"]') });
  }

  globalThis.fw3 = { start, take, put, restore, about };
})();
