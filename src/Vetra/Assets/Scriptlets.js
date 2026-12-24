// Filtre listelerindeki "site##+js(ad, değer, ...)" kurallarını uygular. Kurallar ScriptletRules.cs'ten denetlenmiş veri olarak gelir;
// listeden kod çalıştırılmaz, yapılabilecek her şey aşağıdaki işlevlerdir. Sayfanın kendi betiklerinden önce, her çerçevede çalışır.
(function (DATA, ANY) {
  var host = location.hostname;
  if (!host) { try { host = new URL(self.origin).hostname; } catch (e) { return; } } // about:blank ve srcdoc: üst sayfanın sitesi
  host = host.toLowerCase();

  // Bu siteye uyabilecek adlar: "a.b.com", "b.com" ve uzantısı değişen siteler için "b.*". Çoğu sitede hiç kural yoktur, o zaman veri açılmaz bile.
  var parts = host.split('.'), names = [], n = parts.length;
  var second = n > 2 && /^(co|com|org|net|gov|edu|ac|or|ne|go|gen|web|biz|info|k12|av|bel|tel|name|pol|dr)$/.test(parts[n - 2]);
  for (var i = 0; i < n; i++) {
    names.push(parts.slice(i).join('.'));
    if (i < n - 1) names.push(parts.slice(i, -1).join('.') + '.*');
    if (second && i < n - 2) names.push(parts.slice(i, -2).join('.') + '.*');
  }
  var near = names.some(function (k) { return DATA.indexOf('"' + k + '"') >= 0; });
  function hits(p) { try { return new RegExp(p).test(host); } catch (e) { return false; } } // bozuk bir desen diğer kuralları durdurmasın
  if (!near && !(ANY && hits(ANY))) return;

  var data = JSON.parse(DATA), own = Object.prototype.hasOwnProperty, ids = {};
  function add(list) { list.forEach(function (id) { ids[id] = true; }); }
  names.forEach(function (k) { if (own.call(data.h, k)) add(data.h[k]); });
  Object.keys(data.x).forEach(function (p) { if (hits(p)) add(data.x[p]); });
  var run = Object.keys(ids).map(Number).filter(function (id) {
    var not = own.call(data.n, id) ? data.n[id] : [];
    return !not.some(function (k) { return names.indexOf(k) >= 0; });
  }).sort(function (a, b) { return a - b; });
  if (!run.length) return;

  // ------------------------------------------------------------------ Yardımcılar

  var noop = function () {}, me = document.currentScript, token = Math.random().toString(36).slice(2) + Date.now().toString(36);
  var text = Function.prototype.toString;

  /** "" her şeye uyar, "/.../" düzenli ifadedir, gerisi düz metin aranır. Olumsuzu olan kurallarda baştaki "!" tersine çevirir. */
  function matcher(p, canNegate) {
    p = p || '';
    var not = !!canNegate && p[0] === '!';
    if (not) p = p.slice(1);
    var m = /^\/(.+)\/([imsu]*)$/.exec(p), re = null;
    if (m) { try { re = new RegExp(m[1], m[2]); } catch (e) { return function () { return false; }; } }
    return function (s) { return (p === '' || (re ? re.test(s) : String(s).indexOf(p) >= 0)) !== not; };
  }
  function isObj(v) { return v !== null && (typeof v === 'object' || typeof v === 'function'); }

  /** Çalışan betiği durdurur. Hata yalnızca o betiği keser; konsola ve sayfanın kendi hata yakalayıcısına yansımaz. */
  function abort() { throw new ReferenceError(token); }
  addEventListener('error', function (e) { // sayfanınkinden önce eklenmeli: ekleniş sırasıyla çağrılırlar
    if (String(e.message).indexOf(token) >= 0) { e.preventDefault(); e.stopImmediatePropagation(); }
  });

  function describe(o, k) {
    for (var p = o; p; p = Object.getPrototypeOf(p)) {
      var d = Object.getOwnPropertyDescriptor(p, k);
      if (d) return { own: p === o, d: d };
    }
    return null;
  }

  /** "a.b.c" yolundaki son alana ulaşır. Aradaki nesne henüz yoksa ya da sonradan değişirse, sayfa onu atadığı anda uygulanır. */
  function atPath(path, use) { walk(window, path.replace(/^(?:(?:window|self|globalThis)\.)+/, ''), use); }
  function walk(owner, path, use) {
    var dot = path.indexOf('.');
    if (dot < 0) { use(owner instanceof Storage ? Storage.prototype : owner, path); return; }
    var name = path.slice(0, dot), rest = path.slice(dot + 1), value = owner[name], found = describe(owner, name);
    if (isObj(value)) walk(value, rest, use);
    if (found && (!found.own || !found.d.configurable)) return; // tarayıcının kendi nesneleri (document, HTMLAnchorElement ...) yeniden atanmaz
    var before = found && found.d;
    Object.defineProperty(owner, name, {
      configurable: true, enumerable: before ? before.enumerable : true,
      get: function () { return before && before.get ? before.get.call(this) : value; },
      set: function (v) {
        value = v;
        if (before && before.set) before.set.call(this, v);
        if (isObj(v)) { try { walk(v, rest, use); } catch (e) {} }
      }
    });
  }

  function wrap(owner, name, fn) {
    if (typeof owner[name] !== 'function') return;
    owner[name] = new Proxy(owner[name], { apply: function (target, self, args) { return fn(target, self, args); } });
  }
  function pass(target, self, args) { return Reflect.apply(target, self, args); }

  function ready(fn) {
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', fn, { once: true }); else fn();
  }
  /** Seçiciye uyan öğelere sayfa hazır olunca ve yüklenince uygular; "stay" ise sayfa değiştikçe yeniden. */
  function each(selector, when, fn) {
    var queued = false;
    function go() { queued = false; document.querySelectorAll(selector).forEach(fn); }
    ready(function () {
      go();
      if (/\bstay\b/.test(when || '')) {
        new MutationObserver(function () { if (!queued) { queued = true; requestAnimationFrame(go); } })
          .observe(document.documentElement, { childList: true, subtree: true, attributes: true });
      }
    });
    addEventListener('load', go, { once: true });
  }

  function constant(raw) {
    switch (raw) {
      case 'undefined': return undefined;
      case 'null': return null;
      case 'true': return true;
      case 'false': return false;
      case '': case "''": return '';
      case '[]': case 'emptyArr': return [];
      case '{}': case 'emptyObj': return {};
      case 'noopFunc': return noop;
      case 'trueFunc': return function () { return true; };
      case 'falseFunc': return function () { return false; };
      case 'throwFunc': return function () { throw ''; };
      case 'noopPromiseResolve': return function () { return Promise.resolve(new Response('')); };
      case 'noopPromiseReject': return function () { return Promise.reject(); };
      default: return /^\d+$/.test(raw) ? +raw : raw; // yes, no, on, off
    }
  }
  function stored(raw) { return raw === "''" ? '' : raw === 'emptyArr' ? '[]' : raw === 'emptyObj' ? '{}' : raw; }

  /** "adres" ya da "url:... method:..." koşulu. */
  function request(condition) {
    var tests = condition.split(/\s+/).filter(Boolean).map(function (c) {
      var m = /^(url|method|mode|credentials|destination):(.*)$/.exec(c);
      return m ? [m[1], matcher(m[2], true)] : ['url', matcher(c, true)];
    });
    return function (r) { return tests.length > 0 && tests.every(function (t) { return t[1](r[t[0]] || ''); }); };
  }
  function absolute(u) { try { return new URL(u, document.baseURI).href; } catch (e) { return String(u); } }
  function body(kind) { return kind === 'emptyObj' ? '{}' : kind === 'emptyArr' ? '[]' : kind === 'true' ? 'true' : kind === 'false' ? 'false' : ''; }

  function timer(name, needle, delay, change) {
    var hit = matcher(needle, true), not = delay[0] === '!', ms = not ? delay.slice(1) : delay, any = ms === '' || ms === '*';
    wrap(window, name, function (target, self, args) {
      var code = typeof args[0] === 'function' ? text.call(args[0]) : String(args[0]);
      return pass(target, self, hit(code) && (any || ((Number(args[1]) || 0) === +ms) !== not) ? change(args) : args);
    });
  }
  function drop(args) { return [noop].concat(Array.prototype.slice.call(args, 1)); }
  function speed(factor) {
    var f = parseFloat(factor) || 0.05;
    return function (args) { args = Array.prototype.slice.call(args); args[1] = (Number(args[1]) || 0) * f; return args; };
  }

  function cookie(name, value, reload) {
    var pair = name + '=' + stored(value);
    function has() { return document.cookie.split('; ').indexOf(pair) >= 0; }
    if (has()) return;
    document.cookie = pair + '; path=/';
    if (reload && window === window.top && has()) location.reload(); // yazılamadıysa yenilenmez: sonsuz döngü olmasın
  }

  function storage(area, key, value) {
    if (value !== '$remove$') { area.setItem(key, stored(value)); return; }
    var hit = /^\/.+\/$/.test(key) ? matcher(key) : function (k) { return k === key; };
    Object.keys(area).filter(hit).forEach(function (k) { area.removeItem(k); });
  }

  // ------------------------------------------------------------------ Kurallar

  var rules = {
    'set-constant': function (path, raw) {
      var value = constant(raw);
      atPath(path, function (o, k) {
        var now = o[k];
        if (now !== undefined && now !== null && value !== undefined && value !== null && typeof now !== typeof value) return;
        try { Object.defineProperty(o, k, { configurable: false, enumerable: true, get: function () { return value; }, set: noop }); }
        catch (e) { o[k] = value; }
      });
    },
    'abort-on-property-read': function (path) {
      atPath(path, function (o, k) { Object.defineProperty(o, k, { configurable: false, get: abort, set: noop }); });
    },
    'abort-on-property-write': function (path) {
      atPath(path, function (o, k) { delete o[k]; Object.defineProperty(o, k, { configurable: false, get: noop, set: abort }); });
    },
    'abort-current-script': function (path, needle, source) {
      var hit = matcher(needle), from = matcher(source);
      function check() {
        var s = document.currentScript;
        if (s instanceof HTMLScriptElement && s !== me && (!source || from(s.src)) && hit(s.src ? '' : s.textContent)) abort();
      }
      atPath(path, function (o, k) {
        var found = describe(o, k), d = found && found.d, value = d && d.get ? undefined : o[k];
        if (found && found.own && !d.configurable) return;
        Object.defineProperty(o, k, {
          get: function () { check(); return d && d.get ? d.get.call(this) : value; },
          set: function (v) { check(); if (d && d.get) { if (d.set) d.set.call(this, v); } else value = v; }
        });
      });
    },
    'addEventListener-defuser': function (type, needle) {
      var kind = matcher(type), hit = matcher(needle);
      wrap(EventTarget.prototype, 'addEventListener', function (target, self, args) {
        var h = args[1], code = typeof h === 'function' ? text.call(h) : h && typeof h.handleEvent === 'function' ? text.call(h.handleEvent) : null;
        if (code !== null && kind(args[0]) && hit(code)) return;
        return pass(target, self, args);
      });
    },
    'no-window-open-if': function (needle) {
      var hit = matcher(needle, true);
      wrap(window, 'open', function (target, self, args) {
        if (!hit(Array.prototype.join.call(args, ' '))) return pass(target, self, args);
        // "Pencere açılamadı" denetimi aynı reklamı bu sekmede açmasın diye boş bir pencere varmış gibi davranılır.
        return { closed: false, opener: null, location: { href: 'about:blank', replace: noop, assign: noop }, document: { write: noop, open: noop, close: noop },
          focus: noop, blur: noop, postMessage: noop, moveTo: noop, resizeTo: noop, addEventListener: noop, close: function () { this.closed = true; } };
      });
    },
    'no-setTimeout-if': function (needle, delay) { timer('setTimeout', needle, delay || '', drop); },
    'no-setInterval-if': function (needle, delay) { timer('setInterval', needle, delay || '', drop); },
    'adjust-setTimeout': function (needle, delay, factor) { timer('setTimeout', needle, delay || '1000', speed(factor)); },
    'adjust-setInterval': function (needle, delay, factor) { timer('setInterval', needle, delay || '1000', speed(factor)); },
    'remove-attr': function (list, selector, when) {
      list = list.split('|');
      each(selector || list.map(function (a) { return '[' + a + ']'; }).join(','), when, function (el) {
        list.forEach(function (a) { if (el.hasAttribute(a)) el.removeAttribute(a); });
      });
    },
    'remove-class': function (list, selector, when) {
      list = list.split('|');
      each(selector || list.map(function (c) { return '.' + CSS.escape(c); }).join(','), when, function (el) { el.classList.remove.apply(el.classList, list); });
    },
    'set-attr': function (selector, name, value) {
      each(selector, 'stay', function (el) { if (el.getAttribute(name) !== value) el.setAttribute(name, value); });
    },
    'prevent-fetch': function (condition, kind) {
      var hit = request(condition);
      wrap(window, 'fetch', function (target, self, args) {
        var r = args[0] instanceof Request ? args[0] : null, o = args[1] || {}, url = r ? r.url : absolute(args[0]);
        if (!hit({ url: url, method: o.method || (r ? r.method : 'GET'), mode: o.mode || (r ? r.mode : ''), credentials: o.credentials || '' })) return pass(target, self, args);
        var answer = new Response(body(kind), { status: 200, statusText: 'OK' });
        Object.defineProperty(answer, 'url', { value: url });
        return Promise.resolve(answer);
      });
    },
    'no-xhr-if': function (condition, kind) {
      var hit = request(condition), held = new WeakMap(), X = XMLHttpRequest.prototype;
      wrap(X, 'open', function (target, self, args) {
        var url = absolute(args[1]);
        if (held.has(self)) ['readyState', 'status', 'statusText', 'responseURL', 'response', 'responseText'].forEach(function (k) { delete self[k]; }); // aynı nesne yeniden kullanılıyor
        if (hit({ url: url, method: String(args[0]) })) held.set(self, url); else held.delete(self);
        return pass(target, self, args);
      });
      wrap(X, 'send', function (target, self, args) {
        if (!held.has(self)) return pass(target, self, args);
        var type = self.responseType, plain = type === '' || type === 'text', answer = body(kind);
        var value = plain ? answer : type === 'json' ? JSON.parse(answer || 'null') : type === 'blob' ? new Blob([answer]) : type === 'arraybuffer' ? new ArrayBuffer(0) : null;
        var shown = { readyState: 4, status: 200, statusText: 'OK', responseURL: held.get(self), response: value };
        if (plain) shown.responseText = answer;
        setTimeout(function () {
          Object.keys(shown).forEach(function (k) { Object.defineProperty(self, k, { value: shown[k], configurable: true }); });
          self.dispatchEvent(new Event('readystatechange'));
          self.dispatchEvent(new ProgressEvent('load'));
          self.dispatchEvent(new ProgressEvent('loadend'));
        }, 1);
      });
    },
    'remove-node-text': function (name, needle) {
      var hit = matcher(needle), tag = name.toLowerCase();
      function clean(node) {
        if (node && node.nodeName && node.nodeName.toLowerCase() === tag && node !== me && node.textContent && hit(node.textContent)) node.textContent = '';
      }
      // Satır içi betik çalışmadan hemen önce gözlemciler çağrılır; bu yüzden boşaltılan betik hiç çalışmaz.
      var watch = new MutationObserver(function (list) {
        list.forEach(function (m) {
          clean(m.type === 'characterData' ? m.target.parentNode : m.target);
          m.addedNodes.forEach(function (a) { clean(a); if (a.getElementsByTagName) Array.prototype.forEach.call(a.getElementsByTagName(tag), clean); });
        });
      });
      watch.observe(document, { childList: true, subtree: true, characterData: true });
      addEventListener('load', function () { watch.disconnect(); }, { once: true });
    },
    'set-cookie': function (name, value, path, option, on) { cookie(name, value, option === 'reload' && on === '1'); },
    'set-cookie-reload': function (name, value) { cookie(name, value, true); },
    'remove-cookie': function (needle) {
      var hit = matcher(needle);
      function clear() {
        document.cookie.split('; ').forEach(function (c) {
          var name = c.split('=')[0];
          if (!hit(name)) return;
          var end = name + '=; path=/; expires=Thu, 01 Jan 1970 00:00:00 GMT';
          document.cookie = end;
          for (var i = 0; i < parts.length - 1; i++) document.cookie = end + '; domain=' + parts.slice(i).join('.');
        });
      }
      clear();
      addEventListener('load', clear);
      addEventListener('beforeunload', clear);
    },
    'set-local-storage-item': function (key, value) { storage(localStorage, key, value); },
    'set-session-storage-item': function (key, value) { storage(sessionStorage, key, value); },
    'json-prune': function (remove, required) {
      var paths = remove.split(' ').filter(Boolean), need = (required || '').split(' ').filter(Boolean);
      function visit(o, path, erase) {
        if (!isObj(o)) return false;
        var k = path[0], rest = path.slice(1);
        var keys = k === '[]' ? (Array.isArray(o) ? Object.keys(o) : []) : k === '*' || k === '{}' ? Object.keys(o) : own.call(o, k) ? [k] : [];
        return keys.filter(function (x) {
          if (rest.length) return visit(o[x], rest, erase);
          if (erase) delete o[x];
          return true;
        }).length > 0;
      }
      function prune(o) {
        if (isObj(o) && need.every(function (p) { return visit(o, p.split('.'), false); })) paths.forEach(function (p) { visit(o, p.split('.'), true); });
        return o;
      }
      wrap(JSON, 'parse', function (target, self, args) { return prune(pass(target, self, args)); });
      wrap(Response.prototype, 'json', function (target, self, args) { return pass(target, self, args).then(prune); });
    },
    'noeval-if': function (needle) {
      var hit = matcher(needle);
      wrap(window, 'eval', function (target, self, args) { return hit(args[0]) ? undefined : pass(target, self, args); });
    }
  };

  run.forEach(function (id) {
    var rule = data.r[id];
    try { rules[rule[0]].apply(null, rule.slice(1)); } catch (e) {} // bir kuralın çalışmaması sayfayı ve ötekileri etkilemesin
  });
})(__DATA__, __ANY__);
