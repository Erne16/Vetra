// Vetra sayfa içi çeviri: siteyi yeniden açmadan, ekranda görünen metinleri yerinde çevirir.
// Yalnızca kullanıcı "çevir" deyince çalışır. Görünür (ve ekrana yaklaşan) metinler gruplanıp Vetra'ya gönderilir,
// Vetra çevirtir ve geri yollar; sonradan eklenen içerik (kaydırma, açılan menüler) de aynı şekilde çevrilir.
(function (token) {
  if (window.__vtrRestore) return;
  var SKIP = { SCRIPT: 1, STYLE: 1, NOSCRIPT: 1, CODE: 1, PRE: 1, TEXTAREA: 1, SELECT: 1, OPTION: 1, SVG: 1, CANVAS: 1, IFRAME: 1, KBD: 1, SAMP: 1, MATH: 1 };
  var ATTRS = ['placeholder', 'title', 'alt', 'aria-label'];
  var items = new WeakMap();       // düğüm/öğe+öznitelik -> durum
  var touched = [];                // geri almak için
  var queue = [], sent = {}, nextId = 1, timer = 0, stopped = false;
  var hasLetter = /[A-Za-zÀ-ɏͰ-ϿЀ-ӿ֐-ۿऀ-෿฀-๿぀-ヿ㐀-鿿가-힯]/;

  function skipEl(el) {
    for (var e = el; e && e.nodeType === 1; e = e.parentElement) {
      if (SKIP[e.tagName] || (e.tagName && SKIP[e.tagName.toUpperCase()])) return true;
      if (e.getAttribute && (e.getAttribute('translate') === 'no' || e.isContentEditable === true)) return true;
      if (e.classList && e.classList.contains('notranslate')) return true;
    }
    return false;
  }
  function eligible(text) { var t = text.trim(); return t.length > 1 && t.length < 2000 && hasLetter.test(t); }

  var io = new IntersectionObserver(function (entries) {
    for (var i = 0; i < entries.length; i++) if (entries[i].isIntersecting) { io.unobserve(entries[i].target); collect(entries[i].target); }
  }, { rootMargin: '500px' });

  function collect(el) {
    if (stopped || skipEl(el)) return;
    for (var n = el.firstChild; n; n = n.nextSibling)
      if (n.nodeType === 3 && eligible(n.nodeValue)) push({ node: n });
    for (var i = 0; i < ATTRS.length; i++) {
      var v = el.getAttribute && el.getAttribute(ATTRS[i]);
      if (v && eligible(v)) push({ el: el, attr: ATTRS[i] });
    }
  }
  function keyOf(it) { return it.attr ? it.el : it.node; }
  function valueOf(it) { return it.attr ? it.el.getAttribute(it.attr) : it.node.nodeValue; }
  function push(it) {
    var k = keyOf(it), st = items.get(k) || {};
    var id = it.attr || 'text';
    if (st[id] && st[id].written === valueOf(it)) return;      // bizim yazdığımız çeviri
    if (st[id] && st[id].inflight === valueOf(it)) return;
    st[id] = st[id] || {}; st[id].inflight = valueOf(it); items.set(k, st);
    queue.push(it);
    if (!timer) timer = setTimeout(flush, 120);
  }
  function observeTree(root) {
    if (stopped) return;
    var w = document.createTreeWalker(root, NodeFilter.SHOW_ELEMENT, null);
    var el = root.nodeType === 1 ? root : w.nextNode();
    var count = 0;
    while (el && count++ < 4000) { watch(el); el = w.nextNode(); }
  }
  function watch(el) {
    if (SKIP[el.tagName]) return;
    var has = false;
    for (var n = el.firstChild; n; n = n.nextSibling) if (n.nodeType === 3 && n.nodeValue.trim()) { has = true; break; }
    if (!has) for (var i = 0; i < ATTRS.length; i++) if (el.hasAttribute && el.hasAttribute(ATTRS[i])) { has = true; break; }
    if (has) io.observe(el);
  }

  function flush() {
    timer = 0;
    while (queue.length) {
      var batch = [], chars = 0;
      while (queue.length && batch.length < 50 && chars < 8000) {
        var it = queue.shift(); if (!it.attr && !it.node.isConnected) continue;
        var raw = valueOf(it); if (!raw || !eligible(raw)) continue;
        batch.push({ it: it, raw: raw }); chars += raw.length;
      }
      if (!batch.length) break;
      var id = nextId++;
      sent[id] = batch;
      var texts = batch.map(function (b) { return b.raw.trim(); });
      window.chrome.webview.postMessage(token + '|vtr|' + JSON.stringify({ id: id, texts: texts }));
    }
  }

  function onMessage(e) {
    var d = e.data;
    if (!d || d.vtr === undefined) return;
    var batch = sent[d.vtr]; delete sent[d.vtr];
    if (!batch) return;
    for (var i = 0; i < batch.length; i++) {
      var b = batch[i], it = b.it, k = keyOf(it), st = items.get(k) || {}, slot = it.attr || 'text';
      if (st[slot]) st[slot].inflight = null;
      var out = d.texts && d.texts[i];
      if (!out || stopped) continue;
      if (valueOf(it) !== b.raw) continue;               // bu arada site değiştirmiş
      var lead = b.raw.match(/^\s*/)[0], trail = b.raw.match(/\s*$/)[0];
      var text = lead + out + trail;
      touched.push({ it: it, raw: b.raw });
      st[slot] = { written: text }; items.set(k, st);
      if (it.attr) it.el.setAttribute(it.attr, text); else it.node.nodeValue = text;
    }
  }
  window.chrome.webview.addEventListener('message', onMessage);

  var mo = new MutationObserver(function (muts) {
    if (stopped) return;
    for (var i = 0; i < muts.length; i++) {
      var m = muts[i];
      if (m.type === 'characterData') { if (m.target.parentElement) collect(m.target.parentElement); }
      else if (m.type === 'attributes') { if (m.target.nodeType === 1) collect(m.target); }
      else for (var j = 0; j < m.addedNodes.length; j++) {
        var n = m.addedNodes[j];
        if (n.nodeType === 1) observeTree(n); else if (n.nodeType === 3 && n.parentElement) watch(n.parentElement);
      }
    }
  });
  mo.observe(document.documentElement, { childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ATTRS });

  window.__vtrRestore = function () {
    stopped = true; mo.disconnect(); io.disconnect(); clearTimeout(timer);
    window.chrome.webview.removeEventListener('message', onMessage);
    for (var i = touched.length - 1; i >= 0; i--) {
      var t = touched[i];
      try { if (t.it.attr) t.it.el.setAttribute(t.it.attr, t.raw); else if (t.it.node.isConnected) t.it.node.nodeValue = t.raw; } catch (e) {}
    }
    touched = []; try { delete window.__vtrRestore; } catch (e) { window.__vtrRestore = undefined; }
  };
  observeTree(document.body || document.documentElement);
})('__T__');
