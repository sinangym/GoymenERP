/* Göymen Design Lab — ortak yardımcılar ve SENTETİK veri üreticisi.
 * Bütün veriler deterministik tohumdan üretilir; gerçek müşteri, tedarikçi, kişi veya tutar yoktur.
 * Müşteri/tedarikçi adları yerine kodlar kullanılır (M-0xx, T-0xx). */
(function () {
  'use strict';
  var GL = (window.GL = window.GL || {});

  // ── yardımcılar ──
  GL.rng = function (seed) {
    var s = seed % 2147483647;
    if (s <= 0) s += 2147483646;
    return function () {
      s = (s * 16807) % 2147483647;
      return (s - 1) / 2147483646;
    };
  };
  var nf0 = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 0 });
  var nf1 = new Intl.NumberFormat('tr-TR', { minimumFractionDigits: 1, maximumFractionDigits: 1 });
  GL.fmt = {
    n: function (v) { return nf0.format(v); },
    n1: function (v) { return nf1.format(v); },
    t: function (kg) { return nf1.format(kg / 1000) + ' t'; },
    tl: function (v) {
      if (Math.abs(v) >= 1e6) return nf1.format(v / 1e6) + ' M ₺';
      if (Math.abs(v) >= 1e3) return nf0.format(v / 1e3) + ' B ₺';
      return nf0.format(v) + ' ₺';
    },
    pct: function (v) { return nf1.format(v) + '%'; },
    date: function (d) { return d.toLocaleDateString('tr-TR', { day: '2-digit', month: 'short' }); }
  };
  GL.esc = function (s) {
    return String(s).replace(/[&<>"']/g, function (c) {
      return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
    });
  };
  GL.$ = function (sel, root) { return (root || document).querySelector(sel); };
  GL.$$ = function (sel, root) { return Array.prototype.slice.call((root || document).querySelectorAll(sel)); };
  GL.motionOn = function () {
    return document.documentElement.dataset.motion === 'on' && !window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  };

  // ── ikonlar (Lab'a özgü basit çizimler) ──
  var P = {
    home: 'M3 11l9-7 9 7v9a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z',
    wallet: 'M3 7h15a3 3 0 0 1 3 3v7a3 3 0 0 1-3 3H5a2 2 0 0 1-2-2zM3 7V6a2 2 0 0 1 2-2h11M16 13.5h2',
    factory: 'M3 20V10l5 3V10l5 3V6l3-2v16zM3 20h18M17 20V8h3v12',
    box: 'M21 8l-9-5-9 5 9 5 9-5zM3 8v8l9 5 9-5V8M12 13v8',
    cart: 'M3 4h2l2.4 11h11L21 8H6.2M9 20a1 1 0 1 0 0-.01M18 20a1 1 0 1 0 0-.01',
    spark: 'M12 3l1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8zM19 16l.8 2.2L22 19l-2.2.8L19 22l-.8-2.2L16 19l2.2-.8z',
    cmd: 'M4 5h16v11H4zM8 20h8M12 16v4M8 9l2 2-2 2M12 13h4',
    phone: 'M8 3h8a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zM11 18h2',
    layers: 'M12 3l9 5-9 5-9-5zM3 13l9 5 9-5M3 17.5l9 5 9-5',
    flask: 'M9 3h6M10 3v6L4.5 18.5A1.6 1.6 0 0 0 6 21h12a1.6 1.6 0 0 0 1.5-2.5L14 9V3M7 15h10',
    search: 'M11 4a7 7 0 1 1 0 14 7 7 0 0 1 0-14zM20 20l-4-4',
    mic: 'M12 3a3 3 0 0 1 3 3v6a3 3 0 0 1-6 0V6a3 3 0 0 1 3-3zM5 11a7 7 0 0 0 14 0M12 18v3',
    send: 'M4 12l16-8-6 16-2.5-6.5z',
    x: 'M6 6l12 12M18 6L6 18',
    alert: 'M12 4l9 16H3zM12 10v4M12 17v.5',
    check: 'M5 12l4 4 10-10',
    clock: 'M12 3a9 9 0 1 1 0 18 9 9 0 0 1 0-18zM12 7v5l3 2',
    truck: 'M3 6h11v10H3zM14 10h4l3 3v3h-7M7 19a1.5 1.5 0 1 0 0-.01M17 19a1.5 1.5 0 1 0 0-.01',
    sliders: 'M4 6h10M18 6h2M4 12h4M12 12h8M4 18h12M20 18h0M14 4v4M8 10v4M16 16v4',
    panel: 'M3 4h18v16H3zM9 4v16',
    sort: 'M8 5v14M5 16l3 3 3-3M16 19V5M13 8l3-3 3 3',
    coil: 'M12 4a8 8 0 1 1 0 16 8 8 0 0 1 0-16zM12 8a4 4 0 1 1 0 8 4 4 0 0 1 0-8z',
    gauge: 'M4 16a8 8 0 1 1 16 0M12 16l4-5'
  };
  GL.icon = function (name, size) {
    var s = size || 18;
    return '<svg width="' + s + '" height="' + s + '" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="' + P[name] + '"/></svg>';
  };

  // ── sentetik veri ──
  var r = GL.rng(20270101);
  var today = new Date(2026, 11, 9);
  function day(i) { var d = new Date(today); d.setDate(d.getDate() - i); return d; }

  var series = [];
  for (var i = 59; i >= 0; i--) {
    var d = day(i), wd = d.getDay();
    var weekend = wd === 0 || wd === 6;
    var base = weekend ? 0.35 : 1;
    var prod = Math.round((620 + r() * 180) * base * 1000);
    var ship = Math.round((560 + r() * 220) * base * 1000);
    var plan = Math.round(700 * base * 1000);
    series.push({ d: d, prod: prod, ship: ship, plan: plan });
  }

  var products = [
    ['KP', 'Kare profil', ['20x20x1,5', '30x30x2', '40x40x2', '50x50x3', '60x60x3', '80x80x4', '100x100x4']],
    ['DP', 'Dikdörtgen profil', ['40x20x1,5', '60x30x2', '80x40x2', '100x50x3', '120x60x4']],
    ['BR', 'Yuvarlak boru', ['Ø21,3x2', 'Ø33,7x2,5', 'Ø48,3x2,5', 'Ø60,3x3', 'Ø76,1x3', 'Ø114,3x4']],
    ['GB', 'Galvaniz boru', ['Ø26,9x2', 'Ø42,4x2,5', 'Ø60,3x2,9']],
    ['SR', 'Dilme şerit', ['1,5x120', '2x157', '3x240']],
    ['HB', 'HRC bobin', ['2x1250', '3x1500', '4x1500']]
  ];
  var grades = ['S235JR', 'S275JR', 'S355J2', 'DX51D', 'E235'];
  var depots = ['Ana depo', 'Mamul saha A', 'Mamul saha B', 'Bobin sahası', 'Sevk alanı'];
  var statuses = [['Serbest', 'ok'], ['Rezerve', 'info'], ['Kalite bekliyor', 'warn'], ['Bloke', 'bad'], ['Sevke hazır', 'ok']];

  GL.makeStock = function (n, seed) {
    var rr = GL.rng(seed || 7331), rows = [];
    for (var k = 0; k < n; k++) {
      var p = products[Math.floor(rr() * products.length)];
      var size = p[2][Math.floor(rr() * p[2].length)];
      var isCoil = p[0] === 'HB' || p[0] === 'SR';
      var len = isCoil ? 0 : [6000, 6000, 6000, 12000, 7500][Math.floor(rr() * 5)];
      var pcs = isCoil ? 1 : 20 + Math.floor(rr() * 180);
      var kg = isCoil ? Math.round(8000 + rr() * 17000) : Math.round(pcs * (len / 1000) * (2 + rr() * 9));
      var st = statuses[rr() < 0.62 ? 0 : Math.floor(rr() * statuses.length)];
      var age = Math.floor(rr() * rr() * 240);
      rows.push({
        id: k,
        label: (isCoil ? 'BB' : 'ET') + '-26' + String(100000 + Math.floor(rr() * 899999)),
        code: p[0] + '-' + size.replace(/[^0-9x]/g, '').slice(0, 9),
        name: p[1], size: size,
        grade: isCoil && p[0] === 'HB' ? 'S235JR' : grades[Math.floor(rr() * grades.length)],
        len: len, pcs: pcs, kg: kg,
        depot: isCoil ? 'Bobin sahası' : depots[Math.floor(rr() * depots.length)],
        loc: String.fromCharCode(65 + Math.floor(rr() * 8)) + '-' + (1 + Math.floor(rr() * 24)),
        age: age, status: st[0], tone: st[1],
        heat: 'D' + String(10000 + Math.floor(rr() * 89999))
      });
    }
    return rows;
  };

  GL.data = {
    today: today,
    series: series,
    kpis: {
      shipToday: series[series.length - 1].ship,
      shipPrev: series[series.length - 2].ship,
      openOrdersKg: 4186400,
      openOrdersPrevKg: 4012900,
      overdueTl: 18420000,
      overduePrevTl: 19900000,
      prodToday: series[series.length - 1].prod,
      prodPlan: series[series.length - 1].plan,
      otif: 91.4,
      otifPrev: 89.8,
      approvals: 14,
      approvalsLate: 3
    },
    aging: [
      ['Vadesi gelmemiş', 41.2, 'var(--c6)'],
      ['0–30 gün', 11.8, 'var(--c2)'],
      ['31–60 gün', 4.1, 'var(--c3)'],
      ['61–90 gün', 1.6, 'var(--c4)'],
      ['90+ gün', 0.9, 'var(--c5)']
    ],
    lines: [
      ['Boru hattı 1', 182, 210],
      ['Boru hattı 2', 156, 170],
      ['Profil hattı', 128, 150],
      ['Dilme', 96, 90],
      ['Boyuna kesme', 41, 60]
    ],
    approvals: [
      ['Satış fiyat istisnası', 'Sipariş S-26-04812 · M-014', '2 sa', 'warn'],
      ['Kredi limiti aşımı', 'M-031 · limit %104', '35 dk', 'bad'],
      ['Satın alma talebi', 'HRC 3 mm · 420 t', '5 sa', 'info'],
      ['Fire düzeltmesi', 'Boru hattı 2 · vardiya B', '1 gün', 'warn']
    ],
    risks: [
      ['Gecikebilecek sevkiyat', '6 sipariş · termin ≤ 2 gün, üretim başlamadı', 'bad', 'truck'],
      ['Kritik stok', 'HRC 2 mm · 9 gün karşılama', 'warn', 'coil'],
      ['Yüksek fire', 'Profil hattı · %3,9 (30 gün ort. %2,6)', 'warn', 'factory'],
      ['Kur riski', 'USD açık pozisyon artışı (yönetim görünümü)', 'info', 'wallet']
    ]
  };
})();
