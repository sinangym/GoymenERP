/* Göymen Design Lab — bağımlılıksız SVG grafikler (gerçek piksel boyutunda, ResizeObserver ile). */
(function () {
  'use strict';
  var GL = window.GL;
  var observers = [];

  GL.chartsReset = function () {
    observers.forEach(function (o) { o.disconnect(); });
    observers = [];
  };
  /* ekran değişince başka ResizeObserver'ları da kapat */
  GL.chartsTrack = function (ro) { observers.push(ro); };
  function observe(el, draw) {
    var ro = new ResizeObserver(function () { draw(); });
    ro.observe(el);
    observers.push(ro);
    draw();
  }
  function niceMax(v) {
    var p = Math.pow(10, Math.floor(Math.log10(v)));
    var m = v / p;
    return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * p;
  }

  /* Alan + çizgi: üretim (alan), sevkiyat (çizgi), plan (kesikli) */
  GL.areaChart = function (host, rows, opts) {
    var svg = host.querySelector('svg');
    observe(host, function () {
      var W = host.clientWidth, H = host.clientHeight;
      if (!W || !H) return;
      var m = { l: 44, r: 12, t: 12, b: 26 };
      var iw = W - m.l - m.r, ih = H - m.t - m.b;
      var max = niceMax(Math.max.apply(null, rows.map(function (x) { return Math.max(x.prod, x.ship, x.plan); })) / 1000);
      var n = rows.length;
      function X(i) { return m.l + (i / (n - 1)) * iw; }
      function Y(kg) { return m.t + ih - (kg / 1000 / max) * ih; }
      var prodPts = rows.map(function (x, i) { return X(i).toFixed(1) + ',' + Y(x.prod).toFixed(1); });
      var shipPts = rows.map(function (x, i) { return X(i).toFixed(1) + ',' + Y(x.ship).toFixed(1); });
      var planPts = rows.map(function (x, i) { return X(i).toFixed(1) + ',' + Y(x.plan).toFixed(1); });
      var grid = '', ticks = 4;
      for (var k = 0; k <= ticks; k++) {
        var v = (max / ticks) * k, y = Y(v * 1000);
        grid += '<line x1="' + m.l + '" x2="' + (W - m.r) + '" y1="' + y + '" y2="' + y + '" stroke="var(--line)"/>';
        grid += '<text x="' + (m.l - 8) + '" y="' + (y + 4) + '" text-anchor="end">' + GL.fmt.n(v) + '</text>';
      }
      var step = W < 520 ? 14 : 7, xl = '';
      for (var j = n - 1; j >= 0; j -= step) {
        xl += '<text x="' + X(j) + '" y="' + (H - 6) + '" text-anchor="middle">' + GL.fmt.date(rows[j].d) + '</text>';
      }
      var last = rows[n - 1];
      svg.setAttribute('viewBox', '0 0 ' + W + ' ' + H);
      svg.innerHTML =
        '<defs><linearGradient id="ag" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="var(--c1)" stop-opacity=".34"/><stop offset="1" stop-color="var(--c1)" stop-opacity="0"/></linearGradient></defs>' +
        grid + xl +
        '<polygon points="' + m.l + ',' + (m.t + ih) + ' ' + prodPts.join(' ') + ' ' + (W - m.r) + ',' + (m.t + ih) + '" fill="url(#ag)"/>' +
        '<polyline points="' + prodPts.join(' ') + '" fill="none" stroke="var(--c1)" stroke-width="2.2" stroke-linejoin="round"/>' +
        '<polyline points="' + shipPts.join(' ') + '" fill="none" stroke="var(--c2)" stroke-width="1.8" stroke-linejoin="round"/>' +
        '<polyline points="' + planPts.join(' ') + '" fill="none" stroke="var(--ink-3)" stroke-width="1.2" stroke-dasharray="4 4"/>' +
        '<circle cx="' + X(n - 1) + '" cy="' + Y(last.prod) + '" r="4" fill="var(--c1)" stroke="var(--srf-solid)" stroke-width="2"/>' +
        '<text x="' + (m.l + 4) + '" y="' + (m.t + 10) + '">ton</text>';
      if (opts && opts.animate && GL.motionOn()) {
        var lines = svg.querySelectorAll('polyline');
        lines.forEach(function (pl) {
          var len = pl.getTotalLength ? pl.getTotalLength() : 0;
          pl.style.strokeDasharray = pl.getAttribute('stroke-dasharray') ? '' : len;
          if (!pl.getAttribute('stroke-dasharray')) {
            pl.style.strokeDashoffset = len;
            pl.getBoundingClientRect();
            pl.style.transition = 'stroke-dashoffset 900ms cubic-bezier(.2,0,.38,.9)';
            pl.style.strokeDashoffset = 0;
          }
        });
        opts.animate = false;
      }
    });
  };

  GL.sparkline = function (host, values, color) {
    var svg = host.querySelector('svg');
    observe(host, function () {
      var W = host.clientWidth, H = host.clientHeight;
      if (!W || !H) return;
      var mn = Math.min.apply(null, values), mx = Math.max.apply(null, values), rg = mx - mn || 1;
      var pts = values.map(function (v, i) {
        return ((i / (values.length - 1)) * W).toFixed(1) + ',' + (H - 3 - ((v - mn) / rg) * (H - 6)).toFixed(1);
      });
      svg.setAttribute('viewBox', '0 0 ' + W + ' ' + H);
      svg.innerHTML = '<polyline points="' + pts.join(' ') + '" fill="none" stroke="' + (color || 'var(--c1)') + '" stroke-width="1.8" stroke-linejoin="round" stroke-linecap="round"/>' +
        '<circle cx="' + W + '" cy="' + pts[pts.length - 1].split(',')[1] + '" r="2.6" fill="' + (color || 'var(--c1)') + '"/>';
    });
  };

  /* Yarım daire gösterge: gerçekleşen / plan */
  GL.gauge = function (host, value, target, label) {
    var svg = host.querySelector('svg');
    observe(host, function () {
      var W = host.clientWidth, H = host.clientHeight;
      if (!W || !H) return;
      var cx = W / 2, cy = H - 8, rr = Math.min(W / 2 - 8, H - 16);
      var f = Math.max(0, Math.min(1.15, value / target));
      function pt(a) { return [cx + rr * Math.cos(a), cy + rr * Math.sin(a)]; }
      function arc(frac) {
        var a0 = Math.PI, a1 = Math.PI + Math.PI * Math.min(frac, 1);
        var p0 = pt(a0), p1 = pt(a1);
        return 'M' + p0[0] + ' ' + p0[1] + ' A' + rr + ' ' + rr + ' 0 0 1 ' + p1[0] + ' ' + p1[1];
      }
      svg.setAttribute('viewBox', '0 0 ' + W + ' ' + H);
      svg.innerHTML =
        '<path d="' + arc(1) + '" fill="none" stroke="var(--line-strong)" stroke-width="10" stroke-linecap="round"/>' +
        '<path d="' + arc(f) + '" fill="none" stroke="' + (f >= 0.95 ? 'var(--ok-dot)' : f >= 0.8 ? 'var(--c3)' : 'var(--bad-dot)') + '" stroke-width="10" stroke-linecap="round"/>' +
        '<text x="' + cx + '" y="' + (cy - 8) + '" text-anchor="middle" style="font:600 18px var(--font);fill:var(--ink)">' + GL.fmt.pct(f * 100) + '</text>' +
        '<text x="' + cx + '" y="' + (cy + 6) + '" text-anchor="middle">' + GL.esc(label) + '</text>';
    });
  };

  /* Sayaç: yalnız ilk yüklemede, hareket açıkken */
  GL.countUp = function (el, to, format) {
    if (!GL.motionOn()) { el.textContent = format(to); return; }
    var t0 = performance.now(), dur = 900;
    function tick(t) {
      var p = Math.min(1, (t - t0) / dur), e = 1 - Math.pow(1 - p, 3);
      el.textContent = format(to * e);
      if (p < 1) requestAnimationFrame(tick);
    }
    requestAnimationFrame(tick);
  };
})();
