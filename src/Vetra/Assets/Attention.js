// Vetra dikkat kalkanı (üst çerçevede çalışır). İki şey yapar:
//  1) Kullanıcı sayfayla hiç etkileşmeden başlayan video/ses oynatmayı (autoplay) engeller.
//  2) Ekranın büyük kısmını kaplayan "bülten / abone ol / çerez / uygulamayı indir" örtülerini kaldırır ve kaydırmayı geri verir.
// Giriş formu (parola alanı) içeren, ya da anahtar sözcük taşımayan örtülere dokunmaz. Korumanın kapalı olduğu sitelerde çalışmaz.
(function () {
  try {
    if (window.top !== window) return;
    var off = __OFF__;
    var host = location.hostname.toLowerCase();
    for (var i = 0; i < off.length; i++) if (host === off[i] || host.endsWith('.' + off[i])) return;

    // 1) Otomatik oynatma: kullanıcı etkinliği (tıklama/dokunma/tuş) olmadan play() çağrılarını reddet.
    var proto = HTMLMediaElement.prototype, origPlay = proto.play;
    proto.play = function () {
      var active = navigator.userActivation && navigator.userActivation.hasBeenActive;
      if (!active) {
        try { this.pause(); } catch (e) {}
        return Promise.reject(new DOMException('Autoplay blocked by Vetra', 'NotAllowedError'));
      }
      return origPlay.apply(this, arguments);
    };
    document.addEventListener('DOMContentLoaded', function () {
      document.querySelectorAll('video[autoplay],audio[autoplay]').forEach(function (m) {
        if (!(navigator.userActivation && navigator.userActivation.hasBeenActive)) { m.removeAttribute('autoplay'); try { m.pause(); } catch (e) {} }
      });
    });

    // 2) Örtüler
    var WORDS = /(abone ol|bülten|haber bülteni|e-?bülten|kampanya|indirim kazan|uygulamayı indir|uygulamamızı|newsletter|subscribe|sign up for|get the app|download our app|çerez|cerez|cookie|kabul et|accept all|accept cookies|bildirimleri aç|enable notifications|allow notifications|turn on notifications)/i;
    var done = new WeakSet(), scheduled = false, removed = 0;

    function overlayArea(el, cs) {
      var r = el.getBoundingClientRect();
      var w = Math.max(0, Math.min(r.right, innerWidth) - Math.max(r.left, 0));
      var h = Math.max(0, Math.min(r.bottom, innerHeight) - Math.max(r.top, 0));
      return (w * h) / (innerWidth * innerHeight);
    }
    function suspicious(el) {
      if (done.has(el) || el === document.body || el === document.documentElement) return false;
      var cs = getComputedStyle(el);
      if (cs.position !== 'fixed' && cs.position !== 'sticky') return false;
      if (cs.display === 'none' || cs.visibility === 'hidden' || parseFloat(cs.opacity) === 0) return false;
      var z = parseInt(cs.zIndex, 10);
      if (!(z >= 100)) return false;
      if (overlayArea(el, cs) < 0.45) return false;
      if (el.querySelector('input[type=password],input[autocomplete*=password],input[autocomplete=one-time-code]')) return false; // giriş / doğrulama
      var text = (el.innerText || '').slice(0, 1500);
      if (text.length < 8 || !WORDS.test(text)) return false;
      if (/(giriş yap|oturum aç|sign in|log in|login|ödeme|checkout|payment)/i.test(text) && el.querySelector('input')) return false;
      return true;
    }
    function sweep() {
      scheduled = false;
      var els = document.body ? document.body.querySelectorAll('div,section,aside,dialog,form,iframe') : [];
      for (var i = 0; i < els.length && removed < 6; i++) {
        var el = els[i];
        if (suspicious(el)) {
          done.add(el);
          // Önce en dıştaki tam ekran kaplayıcıyı bul (arka perde ayrı bir kardeş olabilir).
          el.remove(); removed++;
          document.querySelectorAll('div').forEach(function (b) {
            var cs = getComputedStyle(b);
            if (cs.position === 'fixed' && overlayArea(b, cs) > 0.9 && !(b.innerText || '').trim() && !b.querySelector('input,button,a,video,canvas,iframe,img')) b.remove();
          });
          [document.documentElement, document.body].forEach(function (n) {
            if (!n) return; var c = getComputedStyle(n);
            if (c.overflow === 'hidden' || c.overflowY === 'hidden') { n.style.setProperty('overflow', 'auto', 'important'); }
            if (c.position === 'fixed') n.style.setProperty('position', 'static', 'important');
          });
        }
      }
    }
    function schedule() { if (!scheduled) { scheduled = true; setTimeout(sweep, 400); } }
    function start() {
      if (!document.documentElement) return;
      new MutationObserver(schedule).observe(document.documentElement, { childList: true, subtree: true });
      schedule();
    }
    // Betik belge oluşturulurken çalışır: documentElement henüz olmayabilir.
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
    window.addEventListener('load', function () { setTimeout(sweep, 800); });
  } catch (e) {}
})();
