/* Göymen Design Lab ölçüm betiği.
   Kullanım (depo kökünden):  python3 -m http.server 8765  &  node prototypes/goymen-design-lab/tools/measure.js <çıktı-klasörü> [--shots]
   Ölçer: (1) her tema × L0–L4 için en kötü durum kontrastı (sayfa içi WCAG formülü),
          (2) 10.000 satırlık stok tablosunda programlı kaydırma sırasında kare sayısı (perf modu × cam seviyesi).
   UYARI: başsız (headless) Chromium GPU'suz çalışır; FPS mutlak değil, yalnız modlar arası göreli karşılaştırmadır.
   Gerçek karar için hedef istemcilerde (ince istemci/RDP dahil) aynı sayfa açılıp üstteki sayaç okunmalıdır. */
const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
const out = process.argv[2] || '.'; const shots = process.argv.includes('--shots');
const BASE = process.env.LAB_URL || 'http://localhost:8765/prototypes/goymen-design-lab/index.html';
(async () => {
  fs.mkdirSync(out, { recursive: true });
  const b = await chromium.launch();
  const res = { measuredAt: new Date().toISOString(), browser: b.version(), headless: true, contrast: {}, scroll: [] };
  const p = await b.newPage({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1 });
  const errors = []; p.on('pageerror', e => errors.push(e.message));
  await p.goto(BASE + '?theme=light&glass=2&motion=off#temalar'); await p.waitForTimeout(400);
  res.contrast = await p.evaluate(() => {
    const L = { L0: 1, L1: 0.94, L2: 0.82, L3: 0.68, L4: 0.68 }, o = {};
    for (const t of ['light', 'dark', 'burgundy']) {
      const v = GL.readTheme(t); o[t] = {};
      for (const k in L) { const c = GL.contrastTable(v, L[k]); o[t][k] = { ink: +c.ink.toFixed(2), ink2: +c.ink2.toFixed(2), ink3: +c.ink3.toFixed(2) }; }
      for (let a = 0.30; a <= 1.0001; a += 0.01) { if (GL.contrastTable(v, a).ink3 >= 4.5) { o[t].ink3ThresholdOpacity = Math.round(a * 100) / 100; break; } }
    }
    o.spatial = {};
    for (const [lv, aw, ai] of [['L0', 1, 1], ['L1', 0.9, 0.6], ['L2', 0.72, 0.5], ['L3', 0.56, 0.42]]) {
      const a = GL.spatialAlpha(aw, ai); o.spatial[lv] = { effectiveOpacity: +a.toFixed(3) };
      for (const t of ['light', 'dark', 'burgundy']) o.spatial[lv][t] = +GL.contrastTable(GL.readTheme(t), a).ink3.toFixed(2);
    }
    return o;
  });
  const runs = [];
  for (const table of ['opaque', 'glass']) for (const perf of ['quality', 'economy', 'rdp']) for (const glass of ['0', '2', '3']) runs.push({ layout: 'classic', table, perf, glass });
  for (const table of ['opaque', 'glass']) for (const perf of ['quality', 'economy', 'rdp']) for (const glass of ['0', '2', '3']) runs.push({ layout: 'spatial', table, perf, glass });
  for (const { layout, table, perf, glass } of runs) {
    await p.goto(`${BASE}?theme=light&layout=${layout}&backdrop=scene&glass=${glass}&perf=${perf}&motion=off&table=${table}#stok`); await p.waitForTimeout(300);
    await p.click('[data-n="10000"]'); await p.waitForTimeout(400);
    const r = await p.evaluate(() => new Promise(done => {
      const vt = document.getElementById('vt'); let frames = 0, long = 0; const t0 = performance.now();
      let po; try { po = new PerformanceObserver(l => { long += l.getEntries().length; }); po.observe({ type: 'longtask' }); } catch (e) {}
      (function step(t) { frames++; vt.scrollTop += 120; if (t - t0 < 3000) requestAnimationFrame(step); else { po && po.disconnect(); done({ fps: Math.round(frames * 1000 / (t - t0)), longTasks: long, domRows: document.querySelectorAll('.vt-row').length }); } })(t0);
    }));
    res.scroll.push(Object.assign({ layout, table, perf, glass }, r));
  }
  res.pageErrors = errors;
  fs.writeFileSync(path.join(out, 'measurements.json'), JSON.stringify(res, null, 2));
  if (shots) {
    const q = await b.newPage({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 2 });
    const list = [['01-yonetici-L2-acik', 'theme=light&glass=2', 'yonetici'], ['02-yonetici-L3-koyu', 'theme=dark&glass=3', 'yonetici'], ['03-yonetici-L0-bordo', 'theme=burgundy&glass=0', 'yonetici'],
      ['04-stok-L2-acik', 'theme=light&glass=2', 'stok'], ['05-stok-L3-koyu-camtablo', 'theme=dark&glass=3&table=glass', 'stok'], ['06-temalar-acik', 'theme=light&glass=2', 'temalar'], ['07-temalar-bordo', 'theme=burgundy&glass=2', 'temalar'], ['08-yonetici-L4-sahne', 'theme=light&glass=4&backdrop=scene', 'yonetici'],
      ['10-spatial-yonetici-L2-acik', 'layout=spatial&theme=light&glass=2&backdrop=scene', 'yonetici'], ['11-spatial-yonetici-L3-koyu', 'layout=spatial&theme=dark&glass=3&backdrop=scene', 'yonetici'],
      ['12-spatial-yonetici-L2-bordo', 'layout=spatial&theme=burgundy&glass=2&backdrop=scene', 'yonetici'], ['13-spatial-stok-L2-camtablo', 'layout=spatial&theme=light&glass=2&backdrop=scene&table=glass', 'stok'],
      ['14-spatial-temalar-acik', 'layout=spatial&theme=light&glass=2&backdrop=scene', 'temalar'], ['15-yanyana-spatial-L2', 'layout=spatial&theme=light&glass=2&backdrop=scene', 'yanyana']];
    for (const [n, qs, h] of list) { await q.goto(`${BASE}?${qs}&motion=off#${h}`); await q.waitForTimeout(h === 'yanyana' ? 3000 : 600); await q.screenshot({ path: path.join(out, n + '.png') }); }
    await q.setViewportSize({ width: 390, height: 844 });
    await q.goto(`${BASE}?theme=light&glass=2&motion=off#yonetici`); await q.waitForTimeout(500); await q.screenshot({ path: path.join(out, '09-dar-ekran-390.png') });
    await q.goto(`${BASE}?layout=spatial&theme=light&glass=2&backdrop=scene&motion=off#yonetici`); await q.waitForTimeout(500); await q.screenshot({ path: path.join(out, '16-spatial-dar-ekran-390.png'), fullPage: true });
  }
  await b.close();
  console.log(JSON.stringify(res, null, 1));
})();
