// Draait in elke pagina vóór de scripts van de site. Vraagt de browser welke elementen verborgen moeten worden.
(() => {
  const host = window.chrome && window.chrome.webview;
  if (!host || !/^https?:$/.test(location.protocol)) return;
  const send = host.postMessage.bind(host);
  const seen = new Set();
  let sheet = null, css = '', first = true, timer = 0;

  // Een constructable stylesheet wordt niet tegengehouden door het Content-Security-Policy van de site.
  const apply = text => {
    css += text;
    if (!sheet) sheet = new CSSStyleSheet();
    sheet.replaceSync(css);
    if (!document.adoptedStyleSheets.includes(sheet))
      document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];
  };
  host.addEventListener('message', e => {
    if (e.data && typeof e.data.tbCss === 'string' && e.data.tbCss) apply(e.data.tbCss);
    if (e.data && Array.isArray(e.data.tbProc)) procedures(e.data.tbProc);
    if (e.data && typeof e.data.tbPick === 'string') pick(e.data.tbPick, e.data.frame || '');
  });

  // ---- Regels die verder kijken dan css, zoals: verberg het blok waarin het woord Sponsored staat ----

  const OPS = ['has-text', 'upward', 'remove', 'remove-attr', 'remove-class', 'matches-path', 'matches-css', 'matches-css-before', 'matches-css-after', 'matches-attr', 'min-text-length', 'xpath', 'style', 'has', 'not'];
  // Splitst in gewone css en stappen. :has() en :not() blijven css, tenzij er een stap in zit.
  const parse = text => {
    const steps = [];
    let plain = '', quote = '';
    for (let i = 0; i < text.length;) {
      const c = text[i];
      if (c === '\\') { plain += text.slice(i, i + 2); i += 2; continue; }
      if (quote) { if (c === quote) quote = ''; plain += c; i++; continue; }
      if (c === '"' || c === "'") { quote = c; plain += c; i++; continue; }
      const name = c === ':' && /^:([a-z-]+)\(/.exec(text.slice(i, i + 24))?.[1];
      if (!name || !OPS.includes(name)) { plain += c; i++; continue; }
      let depth = 1, j = i + name.length + 2;
      for (; j < text.length && depth; j++) { if (text[j] === '\\') j++; else if (text[j] === '(') depth++; else if (text[j] === ')') depth--; }
      const arg = text.slice(i + name.length + 2, j - 1);
      if ((name === 'has' || name === 'not') && !OPS.some(o => o !== 'has' && o !== 'not' && arg.includes(`:${o}(`))) { plain += text.slice(i, j); i = j; continue; }
      if (plain.trim() || !steps.length) steps.push(['css', plain]);
      plain = '';
      steps.push([name, name === 'has' || name === 'not' ? parse(arg) : arg]);
      i = j;
    }
    if (plain.trim()) steps.push(['css', plain]);
    return steps;
  };
  const pattern = text => { const m = /^\/(.*)\/([imsu]*)$/s.exec(text); return m ? new RegExp(m[1], m[2]) : { test: s => s.includes(text) }; };
  const pseudo = (arg, which) => { const at = arg.indexOf(':'), key = arg.slice(0, at).trim(), want = pattern(arg.slice(at + 1).trim()); return el => want.test(getComputedStyle(el, which).getPropertyValue(key)); };
  // Vanaf dit element verder zoeken: erin, of ernaast bij + en ~.
  const below = (el, css) => {
    if (!/^\s*[+~]/.test(css)) return [...el.querySelectorAll(`:scope ${css}`)];
    return el.parentElement ? [...el.parentElement.querySelectorAll(`:scope > :nth-child(${[...el.parentElement.children].indexOf(el) + 1})${css}`)] : [];
  };
  // from: het element waar :has() of :not() over gaat. self: bij :not() gaat het om het element zelf.
  const run = (steps, from, self) => {
    let now = from ? [from] : null, begin = true;
    for (const [name, arg] of steps) {
      const keep = test => { now = (now ?? [...document.querySelectorAll('*')]).filter(test); };
      if (name === 'css') {
        const css = arg.trim();
        if (!css) now ??= [document.documentElement];
        else if (!now) now = [...document.querySelectorAll(css)];
        else if (/^\s|^[>+~]/.test(arg) || from && begin && !self) now = [...new Set(now.flatMap(el => below(el, css)))];
        else keep(el => el.matches(css));
      }
      else if (name === 'has-text') { const want = pattern(arg); keep(el => want.test(el.textContent)); }
      else if (name === 'min-text-length') keep(el => el.textContent.length >= +arg);
      else if (name === 'has') keep(el => run(arg, el).length > 0);
      else if (name === 'not') keep(el => !run(arg, el, true).length);
      else if (name === 'upward') now = [...new Set((now ?? []).map(el => { if (!/^\d+$/.test(arg)) return el.parentElement?.closest(arg); for (let n = +arg; el && n; n--) el = el.parentElement; return el; }).filter(Boolean))];
      else if (name === 'matches-path') { if (!pattern(arg).test(location.pathname + location.search)) return []; now ??= [document.documentElement]; }
      else if (name === 'matches-css') keep(pseudo(arg, null));
      else if (name === 'matches-css-before') keep(pseudo(arg, '::before'));
      else if (name === 'matches-css-after') keep(pseudo(arg, '::after'));
      else if (name === 'matches-attr') { const m = /^"?(\/.*?\/[imsu]*|[^"=]+)"?(?:="?(.*?)"?)?$/s.exec(arg), key = pattern(m[1]), value = m[2] === undefined ? null : pattern(m[2]); keep(el => [...el.attributes].some(a => (m[1][0] === '/' ? key.test(a.name) : a.name === m[1]) && (!value || value.test(a.value)))); }
      else if (name === 'xpath') { const found = []; for (const el of now ?? [document]) { const r = document.evaluate(arg, el, null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null); for (let i = 0; i < r.snapshotLength; i++) if (r.snapshotItem(i).nodeType === 1) found.push(r.snapshotItem(i)); } now = [...new Set(found)]; }
      if (!now?.length) return [];
      begin = false;
    }
    return now ?? [];
  };
  let procs = [], waiting = 0;
  const DO = ['remove', 'remove-attr', 'remove-class', 'style'];
  const procedures = list => {
    for (const text of list) try {
      const steps = parse(text), last = steps.at(-1);
      procs.push(DO.includes(last[0]) ? { steps: steps.slice(0, -1), act: last } : { steps, act: ['hide'] });
    } catch { }
    execute();
    new MutationObserver(() => { waiting ||= setTimeout(execute, 120); }).observe(document, { childList: true, subtree: true, characterData: true });
  };
  const execute = () => {
    waiting = 0;
    const began = performance.now();
    for (const p of procs) {
      if (p.slow > 5) continue; // Een regel die telkens veel tijd vraagt, zou de pagina doen haperen.
      const start = performance.now();
      try {
        for (const el of run(p.steps)) {
          if (el === document.documentElement || el === document.body) { if (p.act[0] === 'hide' || p.act[0] === 'remove') continue; }
          if (p.act[0] === 'hide') { if (el.style.getPropertyValue('display') !== 'none') el.style.setProperty('display', 'none', 'important'); }
          else if (p.act[0] === 'remove') el.remove();
          else if (p.act[0] === 'remove-attr') { const key = pattern(p.act[1]); for (const a of [...el.attributes]) if (p.act[1][0] === '/' ? key.test(a.name) : a.name === p.act[1]) el.removeAttribute(a.name); }
          else if (p.act[0] === 'remove-class') { const key = pattern(p.act[1]); for (const c of [...el.classList]) if (p.act[1][0] === '/' ? key.test(c) : c === p.act[1]) el.classList.remove(c); }
          else for (const part of p.act[1].split(';')) { const at = part.indexOf(':'); if (at > 0) { const [key, value] = [part.slice(0, at).trim(), part.slice(at + 1).replace('!important', '').trim()]; if (el.style.getPropertyValue(key) !== value) el.style.setProperty(key, value, 'important'); } }
        }
      } catch { p.slow = 9; }
      if (performance.now() - start > 40) p.slow = (p.slow || 0) + 1;
    }
  };

  // "Reclame blokkeren" in het rechtermuismenu: een selector voor wat je aanwees.
  let pointed = null;
  addEventListener('contextmenu', e => { pointed = e.composedPath()[0]; }, true);
  const area = el => { const r = el.getBoundingClientRect(); return r.width * r.height; };
  const plain = name => /^[A-Za-z_][\w-]*$/.test(name) && !/\d{3,}/.test(name); // Namen vol cijfers veranderen bij elk bezoek.
  const path = el => {
    const parts = [];
    for (; el && el !== document.documentElement; el = el.parentElement) {
      if (el === document.body) { parts.unshift('body'); break; }
      const tag = el.localName;
      if (el.id && plain(el.id)) { parts.unshift(`${tag}#${el.id}`); break; }
      let part = tag + [...el.classList].filter(plain).slice(0, 2).map(c => '.' + c).join('');
      if (el.parentElement && [...el.parentElement.children].filter(c => c !== el && c.matches(part)).length)
        part = `${tag}:nth-of-type(${[...el.parentElement.children].filter(c => c.localName === tag).indexOf(el) + 1})`;
      parts.unshift(part);
      if (part.includes('.') && document.querySelectorAll(parts.join(' > ')).length === 1) break;
    }
    return parts.join(' > ');
  };
  const wrap = el => { while (el.parentElement && el.parentElement !== document.body && area(el.parentElement) <= area(el) * 1.4) el = el.parentElement; return el; };
  const pick = (kind, frame) => {
    let el = frame ? [...document.querySelectorAll('iframe,frame,embed,object')].find(f => (f.src || f.data) === frame) || document.activeElement : pointed;
    if (el && el.nodeType !== 1) el = el.parentElement;
    if (el && el.getRootNode() !== document) el = el.getRootNode().host;
    if (!el || el === document.body || el === document.documentElement) return send({ tb: 'pick', selector: '' });
    el = wrap(el);
    if (kind === 'group') {
      // De eerste ouder waarin meer van hetzelfde staat, maar nooit het grootste deel van de pagina.
      for (let up = el; up.parentElement && up.parentElement !== document.body; up = up.parentElement) {
        const twins = [...up.parentElement.children].filter(c => c.localName === up.localName && area(c) > 0);
        if (twins.length < 2) continue;
        if (area(up.parentElement) < innerWidth * innerHeight * 0.6) el = wrap(up.parentElement);
        break;
      }
    }
    if (area(el) > innerWidth * innerHeight * 0.8) return send({ tb: 'pick', selector: '' });
    send({ tb: 'pick', selector: path(el) });
  };

  const collect = root => {
    const classes = [], ids = [];
    const visit = el => {
      if (el.id && typeof el.id === 'string' && !seen.has('#' + el.id)) { seen.add('#' + el.id); ids.push(el.id); }
      if (el.classList) for (const c of el.classList) if (!seen.has('.' + c)) { seen.add('.' + c); classes.push(c); }
    };
    if (root.nodeType === 1) visit(root);
    if (root.querySelectorAll) root.querySelectorAll('[id],[class]').forEach(visit);
    return [classes, ids];
  };
  const pending = new Set();
  const flush = () => {
    timer = 0;
    const classes = [], ids = [];
    for (const node of pending) { const [c, i] = collect(node); classes.push(...c); ids.push(...i); }
    pending.clear();
    if (first || classes.length || ids.length) send({ tb: 'hide', first, classes, ids });
    first = false;
  };
  const schedule = node => { pending.add(node); if (!timer) timer = setTimeout(flush, 40); };

  flush();
  new MutationObserver(records => {
    for (const r of records) {
      if (r.type === 'attributes') schedule(r.target);
      else for (const n of r.addedNodes) if (n.nodeType === 1) schedule(n);
    }
  }).observe(document, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'id'] });
})();
