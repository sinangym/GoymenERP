/* Göymen Design Lab — durum, kontroller, yönlendirme, komut paleti, ölçer. */
(function () {
  'use strict';
  var GL = window.GL, I = GL.icon, esc = GL.esc;
  var KEY = 'goymen-design-lab-v1';
  var EMBED = new URLSearchParams(location.search).get('embed') === '1';
  var DEF = { layout: 'classic', theme: 'light', glass: '2', density: 'standard', motion: 'on', perf: 'quality', backdrop: 'mesh', table: 'opaque', rail: 'open' };
  var AXES = {
    layout: ['Kompozisyon', [['classic', 'Klasik kabuk'], ['spatial', 'Spatial pencere']]],
    theme: ['Tema', [['light', 'Açık'], ['dark', 'Koyu'], ['burgundy', 'Bordo']]],
    glass: ['Cam', [['0', 'L0'], ['1', 'L1'], ['2', 'L2'], ['3', 'L3'], ['4', 'L4']]],
    density: ['Yoğunluk', [['compact', 'Sıkı'], ['standard', 'Standart'], ['comfortable', 'Rahat']]],
    motion: ['Animasyon', [['on', 'Açık'], ['off', 'Kapalı']]],
    perf: ['Performans', [['quality', 'Kalite'], ['balanced', 'Dengeli'], ['economy', 'Ekonomik'], ['rdp', 'RDP/ince istemci']]],
    backdrop: ['Arka plan', [['mesh', 'Renk ağı'], ['scene', 'Sahne'], ['plain', 'Düz']]],
    table: ['Tablo yüzeyi', [['opaque', 'Opak'], ['glass', 'Cam']]]
  };
  var GLASS_NAMES = { 0: 'Opak Enterprise', 1: 'Soft Glass', 2: 'Premium Glass', 3: 'Spatial Glass', 4: 'Kontrollü Liquid' };
  var NAV = [
    ['Ekranlar', [['yonetici', 'home', 'Yönetici özeti'], ['finans', 'wallet', 'Finans ve nakit', 'L2'], ['uretim', 'factory', 'Üretim Intelligence', 'L2'], ['stok', 'box', 'Stok ve etiket'], ['siparis', 'cart', 'Sipariş girişi', 'L2'], ['komuta', 'cmd', 'AI Command Center', 'L2'], ['mobil', 'phone', 'Mobil yönetim', 'L2']]],
    ['Lab', [['temalar', 'layers', 'Tema ve cam karşılaştırma'], ['yanyana', 'panel', 'Üç tema yan yana'], ['deney', 'flask', 'Liquid Glass deneyi']]]
  ];
  var state = Object.assign({}, DEF);
  var qs = new URLSearchParams(location.search);
  var fromUrl = Object.keys(DEF).some(function (k) { return qs.has(k); });
  /* URL parametresi varsa (paylaşılan/ölçüm bağlantısı) kayıtlı ayarlar yok sayılır: sonuç tekrarlanabilir olur */
  if (!fromUrl) { try { Object.assign(state, JSON.parse(localStorage.getItem(KEY) || '{}')); } catch (e) { /* depolama kapalı olabilir */ } }
  Object.keys(DEF).forEach(function (k) { if (qs.has(k)) state[k] = qs.get(k); });

  function apply() {
    var r = document.documentElement;
    r.dataset.labTheme = state.theme; r.dataset.glass = state.glass; r.dataset.density = state.density;
    r.dataset.motion = state.motion; r.dataset.perf = state.perf; r.dataset.backdrop = state.backdrop;
    r.dataset.table = state.table; r.dataset.rail = state.rail; r.dataset.layout = state.layout;
    if (EMBED) r.dataset.embed = '1';
    GL.$$('[data-axis]').forEach(function (b) { b.setAttribute('aria-pressed', String(state[b.dataset.axis] === b.dataset.val)); });
    var gn = GL.$('#glassName'); if (gn) gn.textContent = 'L' + state.glass + ' · ' + GLASS_NAMES[state.glass];
    var dock = GL.$('.dock'); if (dock) dock.classList.toggle('liquid-on', state.glass === '4');
    /* gömülü (yan yana) kopyalar kayıtlı ayarı değiştirmez */
    if (!EMBED) { try { localStorage.setItem(KEY, JSON.stringify(state)); } catch (e) { /* yok say */ } }
  }
  GL.state = state;
  GL.setState = function (patch) {
    var rerender = 'theme' in patch || 'density' in patch || 'layout' in patch || location.hash === '#yanyana';
    Object.assign(state, patch); apply();
    if (rerender) route(); else GL.repaintStock && GL.repaintStock();
  };

  /* ───── Kabuk ───── */
  function shell() {
    var navHtml = NAV.map(function (sec) {
      return '<div class="nav-sec">' + sec[0] + '</div>' + sec[1].map(function (n) {
        return '<a class="nav-btn" href="#' + n[0] + '" data-route="' + n[0] + '">' + I(n[1], 18) + '<span>' + n[2] + '</span>' + (n[3] ? '<em class="tag">' + n[3] + '</em>' : '') + '</a>';
      }).join('');
    }).join('');
    var ctl = Object.keys(AXES).map(function (k) {
      return '<div class="ctl"><span class="lbl" id="lbl-' + k + '">' + AXES[k][0] + '</span><div class="seg" role="group" aria-labelledby="lbl-' + k + '">' +
        AXES[k][1].map(function (o) { return '<button type="button" data-axis="' + k + '" data-val="' + o[0] + '">' + o[1] + '</button>'; }).join('') + '</div></div>';
    }).join('');
    document.body.insertAdjacentHTML('afterbegin',
      '<svg width="0" height="0" style="position:absolute" aria-hidden="true" focusable="false"><defs>' +
      '<filter id="lab-liquid" x="-10%" y="-10%" width="120%" height="120%"><feTurbulence type="fractalNoise" baseFrequency="0.012 0.018" numOctaves="2" seed="7" result="n"/><feGaussianBlur in="n" stdDeviation="2" result="nb"/><feDisplacementMap in="SourceGraphic" in2="nb" scale="18" xChannelSelector="R" yChannelSelector="G"/></filter>' +
      '<filter id="lab-liquid-strong" x="-10%" y="-10%" width="120%" height="120%"><feTurbulence type="fractalNoise" baseFrequency="0.008 0.012" numOctaves="2" seed="3" result="n"/><feGaussianBlur in="n" stdDeviation="3" result="nb"/><feDisplacementMap in="SourceGraphic" in2="nb" scale="46" xChannelSelector="R" yChannelSelector="G"/></filter>' +
      '</defs></svg>' +
      '<div id="backdrop" aria-hidden="true">' + GL.sceneSvg(9, true) + '</div>' +
      '<a class="sr" href="#view">İçeriğe geç</a>' +
      '<div class="app">' +
      '<nav class="g-nav rail liquid-edge" aria-label="Ana menü"><div class="brand"><span class="brand-mark">G</span><span class="brand-text"><b>Göymen ERP</b><small>Design Lab · öneri</small></span></div>' + navHtml +
      '<div class="rail-foot"><button class="icon-btn" id="railBtn" type="button" aria-label="Menüyü daralt/genişlet">' + I('panel', 18) + '</button></div></nav>' +
      '<header class="g-nav top"><div><h1 id="title">—</h1><div class="crumb" id="crumb"></div></div>' +
      '<button class="top-search" id="openPalette" type="button">' + I('search', 16) + '<span>Ekran, komut, etiket ara…</span><kbd>Ctrl K</kbd></button>' +
      '<span class="badge-synth" id="glassName"></span>' +
      '<button class="icon-btn" id="labBtn" type="button" aria-pressed="true" aria-controls="labbar" aria-label="Lab kontrollerini göster/gizle">' + I('sliders', 18) + '</button>' +
      '<button class="icon-btn" type="button" data-ai-open aria-label="Asistanı aç">' + I('spark', 18) + '</button></header>' +
      '<section class="g-nav labbar" id="labbar" aria-label="Lab kontrolleri">' + ctl +
      '<div class="meter" id="meter" aria-live="off"><span>FPS <b id="fps">—</b></span><span>Uzun görev <b id="lt">0</b></span><span>DOM <b id="dom">—</b></span></div></section>' +
      '<main id="view" tabindex="-1"></main></div>' +
      '<nav class="g-over dock liquid-edge" aria-label="Hızlı geçiş">' +
      [['yonetici', 'home', 'Yönetici'], ['stok', 'box', 'Stok'], ['finans', 'wallet', 'Finans'], ['uretim', 'factory', 'Üretim']].map(function (d) { return '<button type="button" data-go="' + d[0] + '" aria-label="' + d[2] + '" title="' + d[2] + '">' + I(d[1], 20) + '</button>'; }).join('') +
      '<span class="sep"></span><button type="button" data-go="temalar" aria-label="Karşılaştırma" title="Karşılaştırma">' + I('layers', 20) + '</button><button type="button" data-ai-open aria-label="Asistan" title="Asistan">' + I('spark', 20) + '</button></nav>' +
      '<div class="scrim" id="scrim"></div>' +
      '<aside class="g-over drawer" id="drawer" role="dialog" aria-modal="true" aria-labelledby="drawerTitle"><div class="drawer-h"><h3 id="drawerTitle">Etiket</h3><button class="icon-btn" type="button" data-close aria-label="Kapat">' + I('x', 18) + '</button></div><div class="drawer-b" id="drawerBody"></div></aside>' +
      '<div class="g-over palette" id="palette" role="dialog" aria-modal="true" aria-label="Komut paleti"><input id="palInput" type="text" role="combobox" aria-expanded="true" aria-controls="palList" placeholder="Ekran veya komut yazın…" autocomplete="off"><ul id="palList" role="listbox"></ul></div>' +
      '<aside class="g-over ai" id="ai" role="dialog" aria-label="Asistan paneli" data-state="idle"><div class="ai-h"><span class="ai-orb" aria-hidden="true"></span><div style="flex:1"><b>Asistan</b><div class="ai-state" id="aiState" aria-live="polite"></div></div><button class="icon-btn" type="button" id="aiClose" aria-label="Kapat">' + I('x', 18) + '</button></div>' +
      '<div class="ai-msgs" id="aiMsgs" aria-live="polite"></div><div class="wave" id="aiWave" aria-hidden="true"></div><div class="ai-sugg" id="aiSugg"></div>' +
      '<form class="ai-in" id="aiForm"><button class="ptt" id="aiPtt" type="button" aria-pressed="false" aria-label="Bas-konuş (simülasyon)">' + I('mic', 18) + '</button><input id="aiInput" type="text" placeholder="Sorunuzu yazın…" aria-label="Soru"><button class="btn pri" type="submit" aria-label="Gönder">' + I('send', 16) + '</button></form></aside>'
    );
  }

  /* ───── Katmanlar ───── */
  var openLayer = null, lastFocus = null;
  GL.showLayer = function (id) {
    if (openLayer && openLayer !== id) GL.hideLayer(openLayer, true);
    lastFocus = document.activeElement;
    openLayer = id;
    GL.$('#' + id).classList.add('on');
    if (id !== 'ai') GL.$('#scrim').classList.add('on');
    var f = GL.$('#' + id + ' input, #' + id + ' button'); if (f) setTimeout(function () { f.focus(); }, 30);
  };
  GL.hideLayer = function (id, silent) {
    var e = GL.$('#' + id); if (e) e.classList.remove('on');
    GL.$('#scrim').classList.remove('on');
    if (openLayer === id) openLayer = null;
    if (!silent && lastFocus && lastFocus.focus) lastFocus.focus();
  };

  /* ───── Yönlendirme ───── */
  function route() {
    var id = (location.hash || '#yonetici').slice(1);
    if (!GL.screens[id]) id = 'yonetici';
    var s = GL.screens[id];
    document.documentElement.dataset.screen = id;
    GL.chartsReset();
    GL.$('#title').textContent = s.title;
    GL.$('#crumb').textContent = s.crumb;
    document.title = s.title + ' — Göymen Design Lab';
    GL.$$('[data-route]').forEach(function (a) { if (a.dataset.route === id) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current'); });
    GL.$$('.dock [data-go]').forEach(function (a) { if (a.dataset.go === id) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current'); });
    var v = GL.$('#view');
    s.render(v);
    v.scrollTop = 0;
  }
  GL.go = function (id) { if (location.hash === '#' + id) route(); else location.hash = id; };

  /* ───── Komut paleti ───── */
  var palItems = [], palSel = 0;
  function palCommands() {
    var cmds = [];
    NAV.forEach(function (s) { s[1].forEach(function (n) { cmds.push({ t: n[2], k: 'Ekran', run: function () { GL.go(n[0]); } }); }); });
    Object.keys(AXES).forEach(function (k) { AXES[k][1].forEach(function (o) { var p = {}; p[k] = o[0]; cmds.push({ t: AXES[k][0] + ': ' + o[1], k: 'Ayar', run: function () { GL.setState(p); } }); }); });
    cmds.push({ t: 'Asistanı aç', k: 'AI', run: function () { GL.showLayer('ai'); } });
    cmds.push({ t: 'Ayarları sıfırla', k: 'Lab', run: function () { GL.setState(Object.assign({}, DEF)); } });
    return cmds;
  }
  function palRender() {
    var q = GL.$('#palInput').value.toLocaleLowerCase('tr-TR');
    palItems = palCommands().filter(function (c) { return !q || c.t.toLocaleLowerCase('tr-TR').indexOf(q) >= 0; }).slice(0, 12);
    palSel = Math.min(palSel, Math.max(0, palItems.length - 1));
    GL.$('#palList').innerHTML = palItems.length ? palItems.map(function (c, i) { return '<li><button type="button" role="option" data-i="' + i + '" aria-selected="' + (i === palSel) + '"><span>' + esc(c.t) + '</span><span class="k">' + c.k + '</span></button></li>'; }).join('') : '<li class="muted" style="padding:12px">Sonuç yok</li>';
  }
  function palRun(i) { var c = palItems[i]; if (!c) return; GL.hideLayer('palette', true); c.run(); }

  /* ───── Ölçer: FPS (rAF) + uzun görev (PerformanceObserver) ───── */
  function meter() {
    var frames = 0, t0 = performance.now(), fps = GL.$('#fps'), lt = GL.$('#lt'), dom = GL.$('#dom'), longN = 0;
    (function tick(t) {
      frames++;
      if (t - t0 >= 1000) {
        var v = Math.round(frames * 1000 / (t - t0)); fps.textContent = v; fps.parentElement.classList.toggle('warn', v < 50);
        dom.textContent = document.getElementsByTagName('*').length;
        frames = 0; t0 = t;
      }
      requestAnimationFrame(tick);
    })(t0);
    try { new PerformanceObserver(function (l) { longN += l.getEntries().length; lt.textContent = longN; lt.parentElement.classList.toggle('warn', longN > 0); }).observe({ type: 'longtask', buffered: true }); } catch (e) { lt.textContent = 'n/d'; }
  }

  /* ───── Başlat ───── */
  function init() {
    shell(); apply(); GL.aiInit(); meter();
    document.addEventListener('click', function (e) {
      var b = e.target.closest('[data-axis]'); if (b) { var p = {}; p[b.dataset.axis] = b.dataset.val; GL.setState(p); return; }
      var g = e.target.closest('[data-go]'); if (g) { GL.hideLayer('drawer', true); GL.go(g.dataset.go); return; }
      if (e.target.closest('[data-ai-open]')) { GL.showLayer('ai'); return; }
      if (e.target.closest('[data-close]') || e.target.id === 'scrim') { GL.hideLayer(openLayer || 'drawer'); return; }
      var pi = e.target.closest('#palList [data-i]'); if (pi) palRun(+pi.dataset.i);
    });
    GL.$('#railBtn').addEventListener('click', function () { GL.setState({ rail: state.rail === 'open' ? 'collapsed' : 'open' }); });
    GL.$('#labBtn').addEventListener('click', function () { var lb = GL.$('#labbar'), h = !lb.hidden; lb.hidden = h; this.setAttribute('aria-pressed', String(!h)); });
    GL.$('#openPalette').addEventListener('click', function () { GL.$('#palInput').value = ''; palSel = 0; palRender(); GL.showLayer('palette'); });
    GL.$('#palInput').addEventListener('input', function () { palSel = 0; palRender(); });
    GL.$('#palInput').addEventListener('keydown', function (e) {
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); palSel = (palSel + (e.key === 'ArrowDown' ? 1 : -1) + palItems.length) % Math.max(1, palItems.length); palRender(); }
      else if (e.key === 'Enter') { e.preventDefault(); palRun(palSel); }
    });
    document.addEventListener('keydown', function (e) {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); GL.$('#openPalette').click(); }
      else if (e.key === 'Escape' && openLayer) { e.preventDefault(); GL.hideLayer(openLayer); }
    });
    if (EMBED || window.matchMedia('(max-width: 860px)').matches) { GL.$('#labbar').hidden = true; GL.$('#labBtn').setAttribute('aria-pressed', 'false'); }
    window.addEventListener('hashchange', route);
    var mq = window.matchMedia('(prefers-reduced-motion: reduce)');
    if (mq.matches && !localStorage.getItem(KEY)) GL.setState({ motion: 'off' });
    route();
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
})();
