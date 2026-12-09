/* Göymen Design Lab — ekranlar. Her ekran {title, crumb, render(root)} döndürür. */
(function () {
  'use strict';
  var GL = window.GL, F = GL.fmt, D = GL.data, I = GL.icon, esc = GL.esc;
  GL.screens = {};

  function delta(cur, prev, goodUp, fmtFn) {
    var diff = cur - prev, pct = prev ? (diff / prev) * 100 : 0;
    var up = diff >= 0, good = goodUp ? up : !up;
    var cls = Math.abs(pct) < 0.5 ? 'flat' : good ? 'up' : 'down';
    return '<span class="delta ' + cls + '">' + (up ? '▲ ' : '▼ ') + F.n1(Math.abs(pct)) + '% <span class="muted">' + esc(fmtFn ? fmtFn(prev) : 'önceki gün') + '</span></span>';
  }
  function srcChip(kind, text) {
    var map = { VAR: ['src-var ok', 'Uç nokta var'], KISMI: ['src-kismi warn', 'Toplama portu gerekli'], SPEC: ['src-yok bad', 'Kararla tanımlı, uç nokta yok'] };
    return '<span class="chip ' + map[kind][0] + '"><i></i>' + map[kind][1] + '</span><span>' + esc(text) + '</span>';
  }
  function kpiCard(o) {
    return '<article class="g-card card kpi" aria-label="' + esc(o.label) + '">' +
      '<div class="lbl">' + I(o.icon, 15) + esc(o.label) + '</div>' +
      '<div class="val"><span data-count="' + o.value + '" data-fmt="' + o.fmt + '">' + o.display + '</span><small>' + esc(o.unit) + '</small></div>' +
      o.delta +
      (o.spark ? '<div class="spark" data-spark="' + o.spark + '"><svg role="img" aria-label="' + esc(o.label) + ' son 30 gün"></svg></div>' : '') +
      '<div class="src">' + srcChip(o.src, o.srcText) + '</div></article>';
  }
  var fmtFns = {
    t: function (v) { return F.n1(v / 1000); },
    tl: function (v) { return F.n1(v / 1e6); },
    pct: function (v) { return F.n1(v); },
    n: function (v) { return F.n(v); }
  };

  /* Spatial hero: günün tek ana sorusu (sevk planı tutuyor mu?) + bugünün üç önceliği.
     Yalnız data-layout=spatial iken görünür (spatial.css). Sayılar sentetik. */
  function heroHtml(k, s) {
    var plan = s[s.length - 1].plan, real = k.shipToday / plan, pct = Math.min(1, real), C = 2 * Math.PI * 54, over = k.shipToday - plan;
    return '<section class="hero" aria-label="Günün özeti">' +
      '<article class="g-card card hero-main">' +
      '<div class="hero-ring" role="img" aria-label="Sevk planı gerçekleşme yüzde ' + F.n(real * 100) + '"><svg viewBox="0 0 120 120"><circle cx="60" cy="60" r="54" fill="none" stroke="var(--line)" stroke-width="10"/>' +
      '<circle cx="60" cy="60" r="54" fill="none" stroke="var(--accent)" stroke-width="10" stroke-linecap="round" stroke-dasharray="' + (C * pct).toFixed(1) + ' ' + C.toFixed(1) + '"/></svg>' +
      '<div class="in"><b>%' + F.n(real * 100) + '</b><span>sevk planı</span></div></div>' +
      '<div><div class="eyebrow">BUGÜN · 09:40 İTİBARIYLA</div><div class="big">' + F.n1(k.shipToday / 1000) + '<small>t sevk edildi</small></div>' +
      '<div class="muted">Plan ' + F.n1(plan / 1000) + ' t · ' + (over >= 0 ? 'plan ' + F.n1(over / 1000) + ' t aşıldı' : 'kalan ' + F.n1(-over / 1000) + ' t') + ' · 14 araç yüklemede</div>' +
      '<div class="pills"><span class="pill">' + I('factory', 14) + 'Üretim <b>' + F.n1(k.prodToday / 1000) + ' t</b></span><span class="pill">' + I('clock', 14) + 'OTIF <b>%' + F.n1(k.otif) + '</b></span><span class="pill">' + I('check', 14) + 'Onay <b>' + k.approvals + '</b></span></div>' +
      '<div class="src">' + srcChip('SPEC', 'EK-26 D-01 · FormulaId bekliyor') + '</div></div></article>' +
      '<article class="g-card card hero-side"><div class="card-h" style="margin:0"><h3>Bugünün üç önceliği</h3><div class="right"><span class="chip">kural motoru · AI değil</span></div></div>' +
      [['Kredi limiti aşımı', 'M-031 · limit %104 · 35 dk', 'bad'], ['Gecikebilecek 6 sevkiyat', 'termin ≤ 2 gün, üretim başlamadı', 'bad'], ['HRC 2 mm kritik stok', '9 gün karşılama · bobin sahası', 'warn']]
        .map(function (x, i) { return '<div class="prio"><span class="n">' + (i + 1) + '</span><div><div class="t">' + esc(x[0]) + '</div><div class="s">' + esc(x[1]) + '</div></div><span class="chip ' + x[2] + '"><i></i>' + (x[2] === 'bad' ? 'Kritik' : 'Uyarı') + '</span></div>'; }).join('') +
      '</article></section>';
  }

  /* ═════════ 1. Yönetici ekranı (Spatial Premium Glass, V25 yönünde özgün) ═════════ */
  GL.screens.yonetici = {
    title: 'Yönetici özeti', crumb: 'Göymen ERP › Ana sayfa',
    render: function (root) {
      var k = D.kpis, s = D.series, last30 = s.slice(-30);
      var hour = 9;
      root.innerHTML =
        '<div class="page-head"><div><h2>Günaydın — sevkiyat plana yakın, iki risk dikkat istiyor</h2>' +
        '<p>9 Aralık 2026 Çarşamba · Demo Metal A.Ş. · veri saati 0' + hour + ':40</p></div>' +
        '<div class="right"><span class="badge-synth">Sentetik demo verisi</span><button class="btn sm" data-go="finans">Finans görünümü</button><button class="btn sm pri" data-ai-open>' + I('spark', 14) + ' Asistana sor</button></div></div>' +

        heroHtml(k, s) +
        '<section class="grid kpis" aria-label="Ana göstergeler">' +
        kpiCard({ label: 'Günlük sevk tonajı', icon: 'truck', value: k.shipToday, fmt: 't', display: F.n1(k.shipToday / 1000), unit: 't', delta: delta(k.shipToday, k.shipPrev, true, function () { return 'dün'; }), spark: 'ship', src: 'SPEC', srcText: 'EK-26 D-01 · FormulaId bekliyor' }) +
        kpiCard({ label: 'Açık sipariş tonajı', icon: 'cart', value: k.openOrdersKg, fmt: 't', display: F.n1(k.openOrdersKg / 1000), unit: 't', delta: delta(k.openOrdersKg, k.openOrdersPrevKg, true, function () { return 'geçen hafta'; }), spark: null, src: 'KISMI', srcText: 'sales/reports/open-orders · gruplu' }) +
        kpiCard({ label: 'Vadesi geçen alacak', icon: 'wallet', value: k.overdueTl, fmt: 'tl', display: F.n1(k.overdueTl / 1e6), unit: 'M ₺', delta: delta(k.overdueTl, k.overduePrevTl, false, function () { return 'geçen hafta'; }), spark: null, src: 'KISMI', srcText: 'reporting/party-aging · cari bazında' }) +
        kpiCard({ label: 'Bugünkü üretim', icon: 'factory', value: k.prodToday, fmt: 't', display: F.n1(k.prodToday / 1000), unit: 't', delta: '<span class="delta flat">plan ' + F.n1(k.prodPlan / 1000) + ' t · %' + F.n(k.prodToday / k.prodPlan * 100) + '</span>', spark: 'prod', src: 'KISMI', srcText: 'manufacturing/orders · emir bazında' }) +
        kpiCard({ label: 'OTIF (30 gün)', icon: 'clock', value: k.otif, fmt: 'pct', display: F.n1(k.otif), unit: '%', delta: delta(k.otif, k.otifPrev, true, function () { return 'önceki 30 gün'; }), spark: null, src: 'KISMI', srcText: 'reporting/otif · sayfa bazında' }) +
        kpiCard({ label: 'Onayımı bekleyen', icon: 'check', value: k.approvals, fmt: 'n', display: String(k.approvals), unit: 'iş', delta: '<span class="delta down">' + k.approvalsLate + ' tanesi SLA dışında</span>', spark: null, src: 'VAR', srcText: 'work/exception-home' }) +
        '</section>' +

        '<section class="grid cols-main">' +
        '<article class="g-card card"><div class="card-h"><h3>Üretim ve sevkiyat — son 60 gün</h3><div class="right legend"><span><i style="background:var(--c1)"></i>Üretim</span><span><i style="background:var(--c2)"></i>Sevkiyat</span><span><i style="background:none;border:1px dashed var(--ink-3)"></i>Plan</span></div></div>' +
        '<div class="fig" id="mainChart"><svg role="img" aria-label="Son 60 gün üretim ve sevkiyat tonajı"></svg></div>' +
        '<div class="src">' + srcChip('SPEC', 'Günlük toplam için backend toplama portu gerekli (Codex paketi DI-01)') + '</div></article>' +
        '<article class="g-card card"><div class="card-h"><h3>Onay bekleyenler</h3><div class="right"><span class="chip info"><i></i>' + D.approvals.length + ' / ' + k.approvals + '</span></div></div><div class="list">' +
        D.approvals.map(function (a) {
          return '<div class="item"><span class="ico ' + (a[3] === 'info' ? '' : a[3]) + '">' + I(a[3] === 'bad' ? 'alert' : 'clock', 16) + '</span><div><div class="t">' + esc(a[0]) + '</div><div class="s">' + esc(a[1]) + ' · ' + esc(a[2]) + '</div></div><button class="btn sm">Aç</button></div>';
        }).join('') +
        '</div><div class="src">' + srcChip('VAR', 'Karar sahip ekranda verilir (mevcut kural)') + '</div></article>' +
        '</section>' +

        '<section class="grid cols-3" style="margin-bottom:var(--gap)">' +
        '<article class="g-card card"><div class="card-h"><h3>Alacak yaşlandırma</h3><div class="right muted sm">M ₺</div></div>' +
        '<div class="stackbar" role="img" aria-label="Alacak yaşlandırma dağılımı">' + D.aging.map(function (a) { var tot = D.aging.reduce(function (t, x) { return t + x[1]; }, 0); return '<span style="width:' + (a[1] / tot * 100) + '%;background:' + a[2] + '" title="' + esc(a[0]) + '"></span>'; }).join('') + '</div>' +
        '<table class="data"><tbody>' + D.aging.map(function (a) { return '<tr><td><span class="legend"><span><i style="background:' + a[2] + '"></i>' + esc(a[0]) + '</span></span></td><td class="r num">' + F.n1(a[1]) + '</td></tr>'; }).join('') + '</tbody></table>' +
        '<div class="src">' + srcChip('KISMI', 'Şirket toplamı sunucuda yok; para birimleri ayrı') + '</div></article>' +
        '<article class="g-card card"><div class="card-h"><h3>Hat bazında üretim — bugün</h3><div class="right muted sm">t · plan çizgisi</div></div><div class="bars">' +
        D.lines.map(function (l) { var mx = 230; return '<div class="bar-row"><span>' + esc(l[0]) + '</span><div class="track"><span style="width:' + (l[1] / mx * 100) + '%;background:' + (l[1] >= l[2] ? 'var(--ok-dot)' : 'var(--c1)') + '"></span><b style="left:' + (l[2] / mx * 100) + '%"></b></div><span class="v num">' + l[1] + ' / ' + l[2] + '</span></div>'; }).join('') +
        '</div><div class="fig" id="gauge" style="height:120px;margin-top:10px"><svg role="img" aria-label="Toplam üretim plan gerçekleşme"></svg></div>' +
        '<div class="src">' + srcChip('KISMI', 'EK-26 PR-01 hat toplamı için port gerekli') + '</div></article>' +
        '<article class="g-card card"><div class="card-h"><h3>Riskler</h3></div><div class="list">' +
        D.risks.map(function (x) { return '<div class="item"><span class="ico ' + (x[2] === 'info' ? '' : x[2]) + '">' + I(x[3], 16) + '</span><div><div class="t">' + esc(x[0]) + '</div><div class="s">' + esc(x[1]) + '</div></div><span class="chip ' + x[2] + '"><i></i>' + (x[2] === 'bad' ? 'Kritik' : x[2] === 'warn' ? 'Uyarı' : 'Bilgi') + '</span></div>'; }).join('') +
        '</div><div class="src">Eşikler OPEN-* · kural motoru deterministik, AI değil</div></article>' +
        '</section>' +

        '<article class="g-card card ai-card"><div class="card-h"><h3>' + I('spark', 15) + ' Asistan önerisi</h3><div class="right"><span class="tag-ai">AI canlıda kapalı · betikli örnek</span></div></div>' +
        '<p style="margin:0 0 8px">Boru hattı 1 için yarın planlanan 6 siparişin ikisinde HRC 2 mm girdisi yetersiz görünüyor. Bobin sahasındaki 3 bobin farklı kalite (S275JR) — kalite ikamesi kararı sizde.</p>' +
        '<div class="src"><span class="chip">Kaynak: inventory.stock-positions</span><span class="chip">manufacturing.plan-status</span><span class="chip">Hesap: deterministik servis</span><button class="btn sm" data-go="stok">Stokta göster</button></div></article>';

      GL.areaChart(GL.$('#mainChart', root), s, { animate: true });
      GL.gauge(GL.$('#gauge', root), k.prodToday, k.prodPlan, 'plan gerçekleşme');
      GL.$$('[data-spark]', root).forEach(function (h) {
        var key = h.dataset.spark;
        GL.sparkline(h, last30.map(function (x) { return x[key]; }), key === 'ship' ? 'var(--c2)' : 'var(--c1)');
      });
      GL.$$('[data-count]', root).forEach(function (el) {
        var to = +el.dataset.count, f = fmtFns[el.dataset.fmt];
        GL.countUp(el, to, f);
      });
    }
  };

  /* ═════════ 4. Yoğun stok tablosu + etiket çekmecesi ═════════ */
  var stockState = { n: 1000, rows: null, q: '', depot: '', status: '', sort: 'label', dir: 1, sel: {}, focus: 0, hidden: {}, view: '' };
  /* İP-21 yönünde: kayıtlı görünüm + dışa aktarım. Lab'da yalnız tarayıcıda (localStorage) ve sentetik veriyle;
     ERP'de görünüm sunucuda kullanıcıya bağlı saklanır, dışa aktarım yetki + denetim kaydı ister (backend). */
  var VIEWS_KEY = 'goymen-design-lab-views-v1';
  var BUILTIN_VIEWS = [
    ['Tümü', { q: '', depot: '', status: '', sort: 'label', dir: 1, hidden: {} }],
    ['Kalite bekleyenler', { q: '', depot: '', status: 'Kalite bekliyor', sort: 'age', dir: -1, hidden: { len: 1, pcs: 1 } }],
    ['Bobin sahası', { q: '', depot: 'Bobin sahası', status: '', sort: 'kg', dir: -1, hidden: { len: 1, pcs: 1, loc: 1 } }],
    ['Sevke hazır — ağırdan hafife', { q: '', depot: '', status: 'Sevke hazır', sort: 'kg', dir: -1, hidden: { age: 1 } }]
  ];
  function userViews() { try { return JSON.parse(localStorage.getItem(VIEWS_KEY) || '[]'); } catch (e) { return []; } }
  function saveUserViews(v) { try { localStorage.setItem(VIEWS_KEY, JSON.stringify(v)); } catch (e) { /* depolama kapalı */ } }
  function visCols() { return COLS.filter(function (c) { return c[0] === 'label' || !stockState.hidden[c[0]]; }); }
  function cellHtml(c, r) {
    var k = c[0];
    if (k === 'status') return '<div><span class="chip ' + r.tone + '"><i></i>' + esc(r.status) + '</span></div>';
    if (k === 'len') return '<div class="r num">' + (r.len ? F.n(r.len) : '—') + '</div>';
    if (k === 'pcs' || k === 'kg') return '<div class="r num">' + F.n(r[k]) + '</div>';
    if (k === 'age') return '<div class="r num">' + r.age + '</div>';
    return '<div' + (c[2] === 'mono' ? ' class="mono"' : '') + '>' + esc(r[k]) + '</div>';
  }
  function csvCell(c, r) {
    var v = c[0] === 'len' && !r.len ? '' : r[c[0]];
    v = String(v);
    return /[;"\n]/.test(v) ? '"' + v.replace(/"/g, '""') + '"' : v;
  }
  function exportCsv() {
    var cols = visCols();
    var lines = [cols.map(function (c) { return c[1]; }).join(';')];
    view.forEach(function (r) { lines.push(cols.map(function (c) { return csvCell(c, r); }).join(';')); });
    var blob = new Blob(['\ufeff' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' });
    var a = document.createElement('a');
    a.href = URL.createObjectURL(blob); a.download = 'etiketler-SENTETIK-' + view.length + '.csv';
    document.body.appendChild(a); a.click(); setTimeout(function () { URL.revokeObjectURL(a.href); a.remove(); }, 500);
  }
  var COLS = [
    ['label', 'Etiket', 'mono', '132px'], ['name', 'Ürün', '', 'minmax(140px,1.2fr)'], ['size', 'Ebat', 'mono', '120px'],
    ['grade', 'Kalite', '', '84px'], ['len', 'Boy (mm)', 'r', '84px'], ['pcs', 'Adet', 'r', '64px'], ['kg', 'Kg', 'r', '92px'],
    ['depot', 'Depo', '', 'minmax(110px,1fr)'], ['loc', 'Lok.', 'mono', '64px'], ['age', 'Yaş (gün)', 'r', '80px'], ['status', 'Durum', '', '140px']
  ];
  GL.screens.stok = {
    title: 'Stok ve etiket', crumb: 'Göymen ERP › Stok › Etiket pozisyonları',
    render: function (root) {
      if (!stockState.rows || stockState.rows.length !== stockState.n) stockState.rows = GL.makeStock(stockState.n);
      var depotOpts = ['Ana depo', 'Mamul saha A', 'Mamul saha B', 'Bobin sahası', 'Sevk alanı'];
      root.innerHTML =
        '<div class="page-head"><div><h2>Etiket pozisyonları</h2><p>Yoğun veri ekranı. Yüzey "Tablo yüzeyi" kontrolüyle opak/yarı saydam karşılaştırılır; kabuk cam seviyesini izler.</p></div>' +
        '<div class="right"><span class="badge-synth">Sentetik demo verisi</span><div class="seg" role="group" aria-label="Satır sayısı"><button data-n="1000" aria-pressed="' + (stockState.n === 1000) + '">1.000 satır</button><button data-n="10000" aria-pressed="' + (stockState.n === 10000) + '">10.000 satır</button></div></div></div>' +
        '<section class="g-table tbl-wrap" aria-label="Etiket tablosu">' +
        '<div class="toolbar"><input class="input" id="q" type="search" placeholder="Etiket, ürün, ebat, döküm no…" aria-label="Tabloda ara" value="' + esc(stockState.q) + '">' +
        '<select class="input" id="depot" aria-label="Depo"><option value="">Tüm depolar</option>' + depotOpts.map(function (d) { return '<option' + (stockState.depot === d ? ' selected' : '') + '>' + d + '</option>'; }).join('') + '</select>' +
        ['Serbest', 'Rezerve', 'Kalite bekliyor', 'Bloke', 'Sevke hazır'].map(function (s) { return '<button class="fchip" data-status="' + s + '" aria-pressed="' + (stockState.status === s) + '">' + s + '</button>'; }).join('') +
        '<span class="muted sm" style="margin-left:auto">↑↓ satır · Enter etiket · Boşluk seç · Esc kapat</span></div>' +
        '<div class="viewbar"><span class="lbl">Görünüm</span><select class="input" id="viewSel" aria-label="Kayıtlı görünüm">' +
        BUILTIN_VIEWS.map(function (v) { return '<option value="b:' + esc(v[0]) + '"' + (stockState.view === 'b:' + v[0] ? ' selected' : '') + '>' + esc(v[0]) + '</option>'; }).join('') +
        userViews().map(function (v) { return '<option value="u:' + esc(v.name) + '"' + (stockState.view === 'u:' + v.name ? ' selected' : '') + '>★ ' + esc(v.name) + '</option>'; }).join('') + '</select>' +
        '<input class="input" id="viewName" type="text" placeholder="Görünüm adı" aria-label="Yeni görünüm adı" style="width:150px"><button class="btn sm" id="viewSave" type="button">Görünümü kaydet</button>' +
        '<button class="btn sm" id="viewDel" type="button"' + (stockState.view.indexOf('u:') === 0 ? '' : ' disabled') + '>Sil</button>' +
        '<span class="colpick" id="colpick"><button class="btn sm" type="button" id="colBtn" aria-expanded="false" aria-controls="colList">Kolonlar (' + visCols().length + '/' + COLS.length + ')</button><div class="g-over" id="colList" role="group" aria-label="Görünür kolonlar">' +
        COLS.map(function (c) { return '<label><input type="checkbox" data-col="' + c[0] + '"' + (c[0] === 'label' ? ' checked disabled' : stockState.hidden[c[0]] ? '' : ' checked') + '>' + c[1] + '</label>'; }).join('') + '</div></span>' +
        '<button class="btn sm" id="csvBtn" type="button" style="margin-left:auto">CSV dışa aktar (görünür satırlar)</button>' +
        '<span class="chip warn"><i></i>ERP\'de dışa aktarım yetki ve denetim kaydı ister</span></div>' +
        '<div class="vt" id="vt" tabindex="0" role="grid" aria-rowcount="0" aria-label="Etiketler, ok tuşlarıyla gezinin">' +
        '<div class="vt-head" role="row">' + visCols().map(function (c) { return '<div role="columnheader" class="' + (c[2] === 'r' ? 'r' : '') + '"><button data-sort="' + c[0] + '">' + c[1] + (stockState.sort === c[0] ? (stockState.dir > 0 ? ' ▲' : ' ▼') : '') + '</button></div>'; }).join('') + '</div>' +
        '<div class="vt-body" id="vtb"></div></div>' +
        '<div class="tbl-foot" id="foot"></div></section>' +
        '<div class="g-over bulk" id="bulk" role="region" aria-label="Toplu işlem"><span id="bulkN"></span><button class="btn sm">Transfer taslağı</button><button class="btn sm">Etiket yazdır</button><button class="btn sm" id="bulkClear">Seçimi temizle</button></div>';
      var cols = visCols().map(function (c) { return c[3]; }).join(' ');
      GL.$('#vt', root).style.setProperty('--cols', cols);
      bindStock(root);
      applyFilter();
      paint(true);
    }
  };
  var view = [];
  function applyFilter() {
    var q = stockState.q.toLocaleLowerCase('tr-TR');
    view = stockState.rows.filter(function (r) {
      if (stockState.depot && r.depot !== stockState.depot) return false;
      if (stockState.status && r.status !== stockState.status) return false;
      if (q && (r.label + ' ' + r.name + ' ' + r.size + ' ' + r.heat + ' ' + r.grade).toLocaleLowerCase('tr-TR').indexOf(q) < 0) return false;
      return true;
    });
    var k = stockState.sort, d = stockState.dir;
    view.sort(function (a, b) { return (a[k] > b[k] ? 1 : a[k] < b[k] ? -1 : 0) * d; });
    stockState.focus = Math.min(stockState.focus, Math.max(0, view.length - 1));
  }
  function rowH() { return parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--row')) || 36; }
  function paint(resetScroll) {
    var vt = GL.$('#vt'), body = GL.$('#vtb');
    if (!vt || !body) return;
    if (resetScroll) vt.scrollTop = 0;
    var h = rowH(), top = vt.scrollTop, vh = vt.clientHeight - 34;
    body.style.height = view.length * h + 'px';
    vt.setAttribute('aria-rowcount', String(view.length + 1));
    var cols = visCols();
    var start = Math.max(0, Math.floor(top / h) - 8), end = Math.min(view.length, Math.ceil((top + vh) / h) + 8);
    var html = '';
    for (var i = start; i < end; i++) {
      var r = view[i];
      html += '<div class="vt-row' + (i === stockState.focus ? ' focus' : '') + '" role="row" aria-rowindex="' + (i + 2) + '" aria-selected="' + (!!stockState.sel[r.id]) + '" data-i="' + i + '" style="top:' + (i * h) + 'px">' +
        cols.map(function (c) { return cellHtml(c, r); }).join('') + '</div>';
    }
    body.innerHTML = html;
    var kg = 0; view.forEach(function (r) { kg += r.kg; });
    var selN = Object.keys(stockState.sel).length;
    GL.$('#foot').innerHTML = '<span><b>' + F.n(view.length) + '</b> / ' + F.n(stockState.rows.length) + ' etiket</span><span>Görünür satırlar toplamı: <b>' + F.t(kg) + '</b></span><span class="chip warn"><i></i>Filtrelenmiş görünüm toplamıdır — şirket stok toplamı değildir</span><span style="margin-left:auto">Satır yüksekliği ' + h + ' px · sanal kaydırma (' + (end - start) + ' DOM satırı)</span>';
    GL.$('#bulk').classList.toggle('on', selN > 0);
    GL.$('#bulkN').textContent = F.n(selN) + ' etiket seçili';
  }
  function bindStock(root) {
    var vt = GL.$('#vt', root), raf = 0;
    vt.addEventListener('scroll', function () { if (!raf) raf = requestAnimationFrame(function () { raf = 0; paint(false); }); });
    GL.$('#q', root).addEventListener('input', function (e) { stockState.q = e.target.value; applyFilter(); paint(true); });
    GL.$('#depot', root).addEventListener('change', function (e) { stockState.depot = e.target.value; applyFilter(); paint(true); });
    GL.$$('[data-status]', root).forEach(function (b) {
      b.addEventListener('click', function () {
        stockState.status = stockState.status === b.dataset.status ? '' : b.dataset.status;
        GL.$$('[data-status]', root).forEach(function (x) { x.setAttribute('aria-pressed', String(x.dataset.status === stockState.status)); });
        applyFilter(); paint(true);
      });
    });
    GL.$$('[data-sort]', root).forEach(function (b) {
      b.addEventListener('click', function () {
        var k = b.dataset.sort;
        stockState.dir = stockState.sort === k ? -stockState.dir : 1; stockState.sort = k;
        GL.screens.stok.render(root);
      });
    });
    GL.$$('[data-n]', root).forEach(function (b) { b.addEventListener('click', function () { stockState.n = +b.dataset.n; stockState.sel = {}; GL.screens.stok.render(root); }); });
    GL.$('#vtb', root).addEventListener('click', function (e) {
      var row = e.target.closest('.vt-row'); if (!row) return;
      stockState.focus = +row.dataset.i; paint(false); GL.openLabel(view[stockState.focus]);
    });
    function applyView(v) { stockState.q = v.q; stockState.depot = v.depot; stockState.status = v.status; stockState.sort = v.sort; stockState.dir = v.dir; stockState.hidden = Object.assign({}, v.hidden); }
    GL.$('#viewSel', root).addEventListener('change', function (e) {
      var val = e.target.value, name = val.slice(2), v = null;
      if (val.indexOf('b:') === 0) BUILTIN_VIEWS.forEach(function (b) { if (b[0] === name) v = b[1]; });
      else userViews().forEach(function (u) { if (u.name === name) v = u.v; });
      if (v) { applyView(v); stockState.view = val; GL.screens.stok.render(root); }
    });
    GL.$('#viewSave', root).addEventListener('click', function () {
      var name = GL.$('#viewName', root).value.trim() || ('Görünüm ' + (userViews().length + 1));
      var list = userViews().filter(function (u) { return u.name !== name; });
      list.push({ name: name, v: { q: stockState.q, depot: stockState.depot, status: stockState.status, sort: stockState.sort, dir: stockState.dir, hidden: stockState.hidden } });
      saveUserViews(list); stockState.view = 'u:' + name; GL.screens.stok.render(root);
    });
    GL.$('#viewDel', root).addEventListener('click', function () {
      var name = stockState.view.slice(2);
      saveUserViews(userViews().filter(function (u) { return u.name !== name; })); stockState.view = 'b:Tümü'; GL.screens.stok.render(root);
    });
    var cp = GL.$('#colpick', root);
    GL.$('#colBtn', root).addEventListener('click', function () { var on = !cp.classList.contains('on'); cp.classList.toggle('on', on); this.setAttribute('aria-expanded', String(on)); });
    GL.$$('[data-col]', root).forEach(function (cb) {
      cb.addEventListener('change', function () {
        if (cb.checked) delete stockState.hidden[cb.dataset.col]; else stockState.hidden[cb.dataset.col] = 1;
        GL.screens.stok.render(root); var c2 = GL.$('#colpick', root); c2.classList.add('on'); GL.$('#colBtn', root).setAttribute('aria-expanded', 'true');
        var again = GL.$('[data-col="' + cb.dataset.col + '"]', root); if (again) again.focus();
      });
    });
    GL.$('#csvBtn', root).addEventListener('click', exportCsv);
    GL.$('#bulkClear', root).addEventListener('click', function () { stockState.sel = {}; paint(false); });
    vt.addEventListener('keydown', function (e) {
      var h = rowH(), n = view.length;
      if (!n) return;
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault();
        stockState.focus = Math.max(0, Math.min(n - 1, stockState.focus + (e.key === 'ArrowDown' ? 1 : -1)));
        var y = stockState.focus * h;
        if (y < vt.scrollTop) vt.scrollTop = y;
        else if (y + h > vt.scrollTop + vt.clientHeight - 34) vt.scrollTop = y + h - vt.clientHeight + 34;
        paint(false);
      } else if (e.key === 'Enter') { e.preventDefault(); GL.openLabel(view[stockState.focus]); }
      else if (e.key === ' ') {
        e.preventDefault();
        var id = view[stockState.focus].id;
        if (stockState.sel[id]) delete stockState.sel[id]; else stockState.sel[id] = 1;
        paint(false);
      }
    });
  }
  GL.repaintStock = function () { if (GL.$('#vt')) paint(false); };

  /* Etiket çekmecesi */
  GL.openLabel = function (r) {
    if (!r) return;
    var rr = GL.rng(r.id + 99), bars = '', x = 0;
    while (x < 300) { var w = 1 + Math.floor(rr() * 3); if (rr() > 0.4) bars += '<rect x="' + x + '" y="0" width="' + w + '" height="54" fill="#111"/>'; x += w + 1; }
    var dr = GL.$('#drawer');
    GL.$('#drawerTitle').textContent = r.label;
    GL.$('#drawerBody').innerHTML =
      '<div class="label-tag" aria-label="Etiket önizlemesi"><div class="lt-h"><span>DEMO METAL A.Ş.</span><span>' + esc(r.label) + '</span></div>' +
      '<svg viewBox="0 0 300 54" preserveAspectRatio="none" role="img" aria-label="Barkod (sentetik)">' + bars + '</svg>' +
      '<div class="lt-g"><div>Ürün<b>' + esc(r.name) + '</b></div><div>Ebat<b>' + esc(r.size) + '</b></div><div>Kalite<b>' + esc(r.grade) + '</b></div>' +
      '<div>Adet<b>' + F.n(r.pcs) + '</b></div><div>Kg<b>' + F.n(r.kg) + '</b></div><div>Döküm<b>' + esc(r.heat) + '</b></div></div></div>' +
      '<div class="note">Etiket yerleşimi mevcut etiket kararlarına bağlıdır; burada yalnız görsel sunum denenir, alan seti değişmez.</div>' +
      '<dl class="kv"><dt>Durum</dt><dd><span class="chip ' + r.tone + '"><i></i>' + esc(r.status) + '</span></dd><dt>Depo / lokasyon</dt><dd>' + esc(r.depot) + ' · ' + esc(r.loc) + '</dd><dt>Yaş</dt><dd>' + r.age + ' gün</dd><dt>Boy</dt><dd>' + (r.len ? F.n(r.len) + ' mm' : '—') + '</dd></dl>' +
      '<div><h4 style="margin:0 0 10px">İz sürme (sentetik)</h4><div class="trace">' +
      [['HRC bobin girişi', 'BB-26' + (r.id * 7 % 900000 + 100000) + ' · tedarikçi T-0' + (10 + r.id % 40)], ['Dilme', 'Şerit ' + (r.id % 3 + 1) + ' · vardiya ' + 'ABC'[r.id % 3]], ['Boru/profil hattı', 'Emir UE-26-' + (3000 + r.id % 900)], ['Etiketleme', esc(r.label) + ' · ' + esc(r.loc)]]
        .map(function (s) { return '<div class="st"><span class="dot"></span><div><b>' + s[0] + '</b><div class="muted sm">' + s[1] + '</div></div></div>'; }).join('') +
      '</div></div><div style="display:flex;gap:8px;flex-wrap:wrap"><button class="btn pri">Transfer taslağı</button><button class="btn">Etiketi yazdır</button><button class="btn" data-ai-open>' + I('spark', 14) + ' Bu etiketi sor</button></div>';
    GL.showLayer('drawer');
  };

  /* ═════════ Tema ve cam yoğunluğu karşılaştırması ═════════ */
  function hexRgb(h) { h = h.trim(); if (h[0] === '#') { var v = h.slice(1); if (v.length === 3) v = v.replace(/./g, '$&$&'); return [parseInt(v.slice(0, 2), 16), parseInt(v.slice(2, 4), 16), parseInt(v.slice(4, 6), 16)]; } var m = h.match(/\d+(\.\d+)?/g); return m ? m.slice(0, 3).map(Number) : [0, 0, 0]; }
  function lum(c) { var a = c.map(function (v) { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }); return 0.2126 * a[0] + 0.7152 * a[1] + 0.0722 * a[2]; }
  function contrast(a, b) { var l1 = lum(a), l2 = lum(b); return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05); }
  function mix(fg, bg, a) { return fg.map(function (v, i) { return v * a + bg[i] * (1 - a); }); }
  GL.contrastTable = function (themeVars, alpha) {
    var srf = themeVars.srf.split(/\s+/).map(Number);
    var ends = [hexRgb(themeVars.bdLight), hexRgb(themeVars.bdDark)];
    var res = {};
    ['ink', 'ink2', 'ink3'].forEach(function (k) {
      var fg = hexRgb(themeVars[k]);
      res[k] = Math.min.apply(null, ends.map(function (bg) { return contrast(fg, mix(srf, bg, alpha)); }));
    });
    return res;
  };
  GL.readTheme = function (theme) {
    var probe = document.createElement('div');
    probe.setAttribute('data-probe', '');
    document.body.appendChild(probe);
    var old = document.documentElement.dataset.labTheme;
    document.documentElement.dataset.labTheme = theme;
    var cs = getComputedStyle(document.documentElement);
    var v = { srf: cs.getPropertyValue('--srf').trim(), ink: cs.getPropertyValue('--ink'), ink2: cs.getPropertyValue('--ink-2'), ink3: cs.getPropertyValue('--ink-3'), bdLight: cs.getPropertyValue('--bd-light'), bdDark: cs.getPropertyValue('--bd-dark') };
    document.documentElement.dataset.labTheme = old;
    probe.remove();
    return v;
  };
  var LEVELS = [
    ['L0', 'Opak Enterprise', 1, 1, 0], ['L1', 'Soft Glass', 0.9, 0.94, 6], ['L2', 'Premium Glass', 0.76, 0.82, 10],
    ['L3', 'Spatial Glass', 0.6, 0.68, 16], ['L4', 'Kontrollü Liquid', 0.6, 0.68, 16]
  ];
  GL.screens.temalar = {
    title: 'Tema ve cam karşılaştırması', crumb: 'Design Lab › Karşılaştırma',
    render: function (root) {
      var themes = [['light', 'Açık'], ['dark', 'Koyu'], ['burgundy', 'Bordo']];
      var cur = document.documentElement.dataset.labTheme || 'light';
      var tv = GL.readTheme(cur);
      root.innerHTML =
        '<div class="page-head"><div><h2>L0–L4 cam seviyeleri, aynı içerik</h2><p>Her karo kendi yüzey opaklığı ve blur değeriyle çizilir. Altındaki sayılar bu tarayıcıda hesaplanan <b>en kötü durum kontrastı</b>dır: yüzey rengi, tema arka planının en açık ve en koyu ucunun üstüne karıştırılır. Blur ortalamayı yumuşattığı için gerçek kontrast genellikle daha iyidir; bu değerler alt sınırdır.</p></div>' +
        '<div class="right"><div class="seg" role="group" aria-label="Karşılaştırılan tema">' + themes.map(function (t) { return '<button data-cmp-theme="' + t[0] + '" aria-pressed="' + (cur === t[0]) + '">' + t[1] + '</button>'; }).join('') + '</div></div></div>' +
        '<section class="cmp" aria-label="Cam seviyesi karoları">' + LEVELS.map(function (L, idx) {
          var c = GL.contrastTable(tv, L[3]);
          var blurCss = L[4] ? 'backdrop-filter:blur(' + L[4] + 'px) saturate(160%);-webkit-backdrop-filter:blur(' + L[4] + 'px) saturate(160%);' : '';
          var navBlur = L[4] ? 'backdrop-filter:blur(' + (L[4] + 8) + 'px) saturate(160%);-webkit-backdrop-filter:blur(' + (L[4] + 8) + 'px) saturate(160%);' : '';
          function cell(name, v, need) { return '<div class="res"><span>' + name + '</span><span class="num ' + (v >= need ? 'pass' : 'fail') + '">' + v.toFixed(2) + ':1 ' + (v >= need ? '✓' : '✗') + '</span></div>'; }
          return '<article class="tile"><div class="tile-scene">' +
            '<div class="tb" style="background:radial-gradient(60% 70% at 15% 20%,var(--amb-1),transparent 70%),radial-gradient(60% 70% at 90% 80%,var(--amb-3),transparent 70%),radial-gradient(50% 60% at 70% 10%,var(--amb-2),transparent 70%),var(--bg)">' + sceneSvg(5, true) + '</div>' +
            '<div class="t-rail' + (idx === 4 ? ' liquid-edge' : '') + '" style="background:rgb(var(--srf)/' + L[2] + ');' + navBlur + 'border:1px solid var(--edge);box-shadow:var(--g-hi)"></div>' +
            '<div class="t-card" style="background:rgb(var(--srf)/' + L[3] + ');' + blurCss + 'border:1px solid var(--edge)"><div class="muted sm">Açık sipariş tonajı</div><div class="v">4.186,4 <small class="muted">t</small></div><div class="sm" style="color:var(--ok)">▲ 4,3% geçen hafta</div></div>' +
            '<div class="t-tbl" style="background:' + (idx === 0 ? 'var(--srf-solid)' : 'rgb(var(--srf)/' + L[3] + ');' + blurCss) + ';border:1px solid var(--edge)"><div><span class="mono">ET-26418220</span><span class="num">1.920 kg</span></div><div><span class="mono">ET-26409113</span><span class="num">3.410 kg</span></div><div><span class="mono">BB-26388012</span><span class="num">18.240 kg</span></div></div>' +
            '</div><div class="tile-info"><h4>' + L[0] + ' · ' + L[1] + '</h4>' +
            '<div class="muted sm">Kart opaklığı %' + Math.round(L[3] * 100) + ' · blur ' + L[4] + ' px' + (idx === 4 ? ' · SVG kırılma yalnız dock/ray' : '') + '</div>' +
            cell('Ana metin (≥4,5)', c.ink, 4.5) + cell('İkincil metin (≥4,5)', c.ink2, 4.5) + cell('Üçüncül/etiket (≥4,5)', c.ink3, 4.5) +
            '</div></article>';
        }).join('') + '</section>' +
        '<section class="grid" style="grid-template-columns:minmax(0,1fr) minmax(0,1fr);margin-top:var(--gap)">' +
        '<article class="g-card card"><div class="card-h"><h3>Tüm temalar × seviyeler — üçüncül metin alt sınırı</h3></div><div class="scroll"><table class="data"><thead><tr><th>Tema</th>' + LEVELS.map(function (L) { return '<th class="r">' + L[0] + '</th>'; }).join('') + '<th class="r">Eşik opaklık*</th></tr></thead><tbody>' +
        themes.map(function (t) {
          var v = GL.readTheme(t[0]);
          var thr = '—';
          for (var a = 0.3; a <= 1.0001; a += 0.01) { var c = GL.contrastTable(v, a); if (c.ink3 >= 4.5) { thr = '%' + Math.round(a * 100); break; } }
          return '<tr><td>' + t[1] + '</td>' + LEVELS.map(function (L) { var c = GL.contrastTable(v, L[3]).ink3; return '<td class="r num ' + (c >= 4.5 ? 'pass' : 'fail') + '">' + c.toFixed(2) + '</td>'; }).join('') + '<td class="r num">' + thr + '</td></tr>';
        }).join('') + '</tbody></table></div>' +
        '<p class="muted sm">* Üçüncül metnin en kötü arka planda 4,5:1 sağladığı en düşük yüzey opaklığı (bu Lab paletiyle). Prompt1\'deki "%72" tek bir varsayıma dayanıyordu; eşik tema ve arka plana göre değişir — burada ölçülerek gösterilir.</p></article>' +
        spatialContrastCard(themes) +
        '<article class="g-card card"><div class="card-h"><h3>Nasıl okunur</h3></div><ul style="margin:0;padding-left:18px;display:grid;gap:6px">' +
        '<li><b>Ölçüm:</b> kontrast sayıları bu sayfada WCAG 2.2 formülüyle hesaplanır (bağıl parlaklık).</li>' +
        '<li><b>Ölçüm:</b> üstteki FPS ve uzun görev sayacı sizin cihazınızda canlıdır; "Performans" modunu değiştirip yoğun tabloda kaydırarak karşılaştırın.</li>' +
        '<li><b>Çıkarım:</b> başarısız hücre o tema/seviyede o metin tonunun içerik yüzeyinde kullanılamayacağı anlamına gelir; yüzey opaklığı artırılır ya da metin tonu koyulaştırılır.</li>' +
        '<li><b>Öneri:</b> karar, bu tabloya + gerçek cihaz (ince istemci/RDP dahil) FPS ölçümüne + kullanıcı değerlendirmesine göre verilir.</li></ul></article></section>';
      GL.$$('[data-cmp-theme]', root).forEach(function (b) { b.addEventListener('click', function () { GL.setState({ theme: b.dataset.cmpTheme }); }); });
    }
  };

  /* Spatial pencere: iç yüzeyin etkin opaklığı = 1 − (1 − pencere) × (1 − iç yüzey). Değerler spatial.css ile aynı. */
  var SPATIAL = [['L0', 1, 1], ['L1', 0.9, 0.6], ['L2', 0.72, 0.5], ['L3', 0.56, 0.42]];
  /* Temaya özel iç yüzey opaklığı (spatial.css ile aynı): A2b'de bordo L3/L4 üçüncül metin kontrastı için %72 */
  var SPATIAL_THEME_IN = { burgundy: { L3: 0.72 } };
  GL.spatialInner = function (theme, lv, def) { return (SPATIAL_THEME_IN[theme] && SPATIAL_THEME_IN[theme][lv]) || def; };
  GL.spatialAlpha = function (aw, ai) { return 1 - (1 - aw) * (1 - ai); };
  function spatialContrastCard(themes) {
    return '<article class="g-card card" style="grid-column:1/-1;order:3"><div class="card-h"><h3>Spatial pencere — iç yüzey etkin opaklığı ve üçüncül metin alt sınırı</h3><div class="right"><span class="chip">blur yalnız pencerede</span></div></div><div class="scroll"><table class="data"><thead><tr><th>Seviye</th><th class="r">Pencere</th><th class="r">İç yüzey</th><th class="r">Etkin</th>' +
      themes.map(function (t) { return '<th class="r">' + t[1] + '</th>'; }).join('') + '</tr></thead><tbody>' +
      SPATIAL.map(function (L) {
        var a = GL.spatialAlpha(L[1], L[2]);
        return '<tr><td>' + L[0] + '</td><td class="r num">%' + Math.round(L[1] * 100) + '</td><td class="r num">%' + Math.round(L[2] * 100) + '</td><td class="r num">%' + Math.round(a * 100) + '</td>' +
          themes.map(function (t) { var ai = GL.spatialInner(t[0], L[0], L[2]), at = GL.spatialAlpha(L[1], ai), c = GL.contrastTable(GL.readTheme(t[0]), at).ink3; return '<td class="r num ' + (c >= 4.5 ? 'pass' : 'fail') + '"' + (ai !== L[2] ? ' title="iç yüzey %' + Math.round(ai * 100) + ', etkin %' + Math.round(at * 100) + '"' : '') + '>' + c.toFixed(2) + (ai !== L[2] ? '*' : '') + '</td>'; }).join('') + '</tr>';
      }).join('') + '</tbody></table></div><p class="muted sm">Pencerenin altında bulanık sahne vardır; iç kartlar blur kullanmaz. Hesap yine en kötü durum alt sınırıdır. Deneysel değerlerdir (bağlayıcı değil). * Bordo L3/L4: iç yüzey %72 (A2b kontrast düzeltmesi; önceki %42 ile 3,70:1 idi).</p></article>';
  }

  /* ═════════ Üç tema yan yana (aynı ekran, aynı cam seviyesi) ═════════ */
  var sbsScreen = 'yonetici';
  GL.screens.yanyana = {
    title: 'Üç tema yan yana', crumb: 'Design Lab › Karşılaştırma',
    render: function (root) {
      var st = GL.state, themes = [['light', 'Açık'], ['dark', 'Koyu'], ['burgundy', 'Bordo']];
      var common = 'embed=1&motion=off&glass=' + st.glass + '&layout=' + st.layout + '&perf=' + st.perf + '&backdrop=' + st.backdrop + '&density=' + st.density + '&table=' + st.table;
      root.innerHTML = '<div class="page-head"><div><h2>Açık · Koyu · Bordo — aynı ekran, aynı ayar</h2><p>Üstteki Lab kontrolleri (cam seviyesi, kompozisyon, performans, yoğunluk, tablo yüzeyi) üç kopyaya birlikte uygulanır. Her kopya 1280×820 çizilip küçültülür; etkileşimlidir. Üç canlı blur katmanı aynı anda çalıştığı için bu sayfanın FPS değeri tek ekranı temsil etmez.</p></div>' +
        '<div class="right"><div class="seg" role="group" aria-label="Karşılaştırılan ekran">' + [['yonetici', 'Yönetici'], ['stok', 'Stok'], ['temalar', 'Cam seviyeleri']].map(function (x) { return '<button data-sbs="' + x[0] + '" aria-pressed="' + (sbsScreen === x[0]) + '">' + x[1] + '</button>'; }).join('') + '</div></div></div>' +
        '<section class="sbs" aria-label="Tema karşılaştırması">' + themes.map(function (t) {
          return '<figure><div class="frame"><iframe title="' + t[1] + ' tema — ' + esc(sbsScreen) + '" loading="lazy" src="index.html?' + common + '&theme=' + t[0] + '#' + sbsScreen + '"></iframe></div><figcaption><b>' + t[1] + '</b><span>L' + st.glass + ' · ' + (st.layout === 'spatial' ? 'Spatial' : 'Klasik') + ' · ' + esc(st.perf) + '</span></figcaption></figure>';
        }).join('') + '</section>';
      GL.$$('[data-sbs]', root).forEach(function (b) { b.addEventListener('click', function () { sbsScreen = b.dataset.sbs; GL.screens.yanyana.render(root); }); });
      var frames = GL.$$('.sbs .frame', root);
      var ro = new ResizeObserver(function () { frames.forEach(function (f) { var ifr = f.querySelector('iframe'); ifr.style.transform = 'scale(' + (f.clientWidth / 1280) + ')'; }); });
      frames.forEach(function (f) { ro.observe(f); });
      GL.chartsTrack && GL.chartsTrack(ro);
    }
  };

  /* ═════════ Liquid Glass deneyi (izole) ═════════ */
  GL.screens.deney = {
    title: 'Liquid Glass deneyi', crumb: 'Design Lab › İzole deney',
    render: function (root) {
      var isChromium = !!window.chrome && /Chrome|Chromium|Edg\//.test(navigator.userAgent) && !/Firefox/.test(navigator.userAgent);
      root.innerHTML = '<div class="page-head"><div><h2>Kontrollü Liquid Glass — izole deney</h2><p>SVG <code>feDisplacementMap</code> ile kenar kırılması. Üretim ERP\'sine eklenmez; yalnız görsel karşılaştırma ve performans ölçümü içindir. Merceği sürükleyin.</p></div>' +
        '<div class="right"><span class="chip ' + (isChromium ? 'ok' : 'warn') + '"><i></i>' + (isChromium ? 'Chromium: SVG kırılma çizilir' : 'Bu tarayıcı SVG backdrop kırılmasını çizmeyebilir (Safari @supports testi yanıltır)') + '</span></div></div>' +
        '<div class="grid" style="grid-template-columns:minmax(0,1fr) minmax(0,1fr)">' +
        '<article class="g-card card"><div class="card-h"><h3>CSS buzlu cam (L2/L3)</h3></div><div class="lq-stage" id="st1">' + sceneSvg(3) + '<div class="lq-lens css" data-drag></div></div></article>' +
        '<article class="g-card card"><div class="card-h"><h3>SVG kırılma (L4)</h3></div><div class="lq-stage" id="st2">' + sceneSvg(3) + '<div class="lq-lens svg" data-drag></div></div></article></div>' +
        '<div class="note" style="margin-top:var(--gap)">WebGL kırılma (shader) bu ilk teslimatta kurulmadı; gerekiyorsa aynı izole sayfada, bağımlılıksız ham WebGL ile ve ayrı ölçümle denenir. Sonuçlar: <b>Ölçüm</b> FPS sayacından, <b>Çıkarım</b> tarayıcı uyumundan.</div>';
      GL.$$('[data-drag]', root).forEach(function (lens) {
        var st = lens.parentElement, dx = 0, dy = 0, on = false;
        lens.addEventListener('pointerdown', function (e) { on = true; lens.setPointerCapture(e.pointerId); var r = lens.getBoundingClientRect(); dx = e.clientX - r.left; dy = e.clientY - r.top; });
        lens.addEventListener('pointermove', function (e) { if (!on) return; var s = st.getBoundingClientRect(); lens.style.left = (e.clientX - s.left - dx) + 'px'; lens.style.top = (e.clientY - s.top - dy) + 'px'; });
        lens.addEventListener('pointerup', function () { on = false; });
      });
    }
  };
  function sceneSvg(seed, noText) {
    var rr = GL.rng(seed * 101), sh = '';
    for (var i = 0; i < 14; i++) {
      var cx = rr() * 100, cy = rr() * 100, r = 6 + rr() * 16;
      sh += '<circle cx="' + cx + '%" cy="' + cy + '%" r="' + r + '%" fill="var(--c' + (1 + (i % 5)) + ')" opacity="' + (0.35 + rr() * 0.4) + '"/>';
    }
    for (var j = 0; j < 7; j++) sh += '<rect x="' + (j * 15) + '%" y="62%" width="9%" height="40%" rx="12" fill="var(--ink)" opacity="0.08"/>';
    if (!noText) sh += '<text x="6%" y="22%" style="font:700 44px var(--font);fill:var(--ink);opacity:.75">4.186,4 t</text><text x="6%" y="32%" style="font:500 15px var(--font);fill:var(--ink-2)">Açık sipariş tonajı · sentetik</text>';
    return '<svg width="100%" height="100%" aria-hidden="true">' + sh + '</svg>';
  }
  GL.sceneSvg = sceneSvg;

  /* ═════════ Sıradaki ekranlar (Faz L2) ═════════ */
  var NEXT = {
    finans: ['Finans ve nakit akışı', 'Tahsilat/ödeme, banka mutabakat durumu, yaşlandırma, 13 haftalık nakit planı (FNS-D135 servisi gelince). Grafik kütüphanesi kararı bu ekranla ölçülecek.'],
    uretim: ['Üretim Intelligence', 'Hat/vardiya tonajı, kütle dengesi sapması (EK-26 PR-01), fire oranı, iş merkezi kuyruğu.'],
    siparis: ['Sipariş ve veri giriş', 'Yoğun form: combobox, birimli sayı alanı, satır tablosu, doğrulama ve çatışma durumları — cam yalnız kabukta, alanlar opak karşılaştırmalı.'],
    komuta: ['AI Command Center', 'ULTRON tarzı tam ekran asistan: bas-konuş, durum animasyonları, kaynaklı cevap kartı, grafik. Ses sağlayıcısı kararı bekliyor; sentetik veriyle.'],
    mobil: ['Mobil yönetim ekranı', '390 px yönetici paneli: KPI kartları, onay kartları, alt dock. Masaüstü ekranının dar ekran davranışı şimdiden pencereyi daraltarak görülebilir.']
  };
  Object.keys(NEXT).forEach(function (k) {
    GL.screens[k] = {
      title: NEXT[k][0], crumb: 'Design Lab › Faz L2', render: function (root) {
        root.innerHTML = '<div class="g-card card state"><span class="ico">' + I('layers', 18) + '</span><h3>' + esc(NEXT[k][0]) + ' — Faz L2</h3><p style="max-width:60ch">' + esc(NEXT[k][1]) + '</p><p class="muted sm">İlk teslimat önceliği: yönetici ekranı, yoğun stok tablosu, tema karşılaştırması (talimat §5). Bu ekran aynı ortak bileşenlerle sıradaki adımda yapılır.</p><button class="btn pri" data-go="yonetici">Yönetici ekranına dön</button></div>';
      }
    };
  });
})();
