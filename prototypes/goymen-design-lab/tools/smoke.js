/* Göymen Design Lab — duman testi (A2b): bütün ekranlar × bütün performans modları × iki kompozisyon.
   Kullanım (depo kökünden):  python3 -m http.server 8765  &  node prototypes/goymen-design-lab/tools/smoke.js
   Başarısızlık: pageerror, konsol hatası, boş #view, ya da stok etkileşimlerinin (görünüm kaydet, kolon gizle, CSV) çalışmaması. */
const { chromium } = require('playwright');
const BASE = process.env.LAB_URL || 'http://localhost:8765/prototypes/goymen-design-lab/index.html';
const SCREENS = ['yonetici', 'finans', 'uretim', 'stok', 'siparis', 'komuta', 'mobil', 'temalar', 'yanyana', 'deney'];
const PERFS = ['quality', 'balanced', 'economy', 'rdp'];
(async () => {
  const b = await chromium.launch();
  const p = await b.newPage({ viewport: { width: 1440, height: 900 }, acceptDownloads: true });
  const errs = []; let ctx = '';
  p.on('pageerror', e => errs.push(`${ctx} pageerror: ${e.message}`));
  p.on('console', m => { if (m.type() === 'error') errs.push(`${ctx} console: ${m.text()}`); });
  let n = 0;
  for (const layout of ['classic', 'spatial']) for (const perf of PERFS) for (const s of SCREENS) {
    ctx = `${layout}/${perf}/${s}`;
    await p.goto(`${BASE}?layout=${layout}&perf=${perf}&glass=3&theme=${['light', 'dark', 'burgundy'][n % 3]}&motion=off#${s}`);
    await p.waitForTimeout(s === 'yanyana' ? 1500 : 250);
    const ok = await p.evaluate(() => document.documentElement.dataset.perf + '|' + (document.getElementById('view').children.length > 0));
    if (!ok.endsWith('true') || !ok.startsWith(perf)) errs.push(`${ctx} boş görünüm veya mod uygulanmadı (${ok})`);
    n++;
  }
  /* Stok etkileşimleri her modda */
  for (const perf of PERFS) {
    ctx = `stok-etkileşim/${perf}`;
    await p.goto(`${BASE}?layout=spatial&perf=${perf}&glass=2&motion=off#stok`); await p.waitForTimeout(300);
    await p.evaluate(() => localStorage.removeItem('goymen-design-lab-views-v1'));
    await p.selectOption('#depot', 'Bobin sahası'); await p.fill('#viewName', 'Duman ' + perf); await p.click('#viewSave'); await p.waitForTimeout(150);
    const saved = await p.$eval('#viewSel', s => s.value);
    if (saved !== 'u:Duman ' + perf) errs.push(`${ctx} görünüm kaydedilmedi (${saved})`);
    await p.click('#colBtn'); await p.click('[data-col="grade"]'); await p.waitForTimeout(150);
    const cols = await p.$$eval('.vt-head [role=columnheader]', h => h.length);
    if (cols !== 10) errs.push(`${ctx} kolon gizleme beklenmedik (${cols})`);
    const [dl] = await Promise.all([p.waitForEvent('download'), p.click('#csvBtn')]);
    const fn = dl.suggestedFilename(); if (!/^etiketler-SENTETIK-\d+\.csv$/.test(fn)) errs.push(`${ctx} CSV adı ${fn}`);
    await p.focus('#vt'); await p.keyboard.press('Enter'); await p.waitForTimeout(200);
    if (!(await p.$eval('#drawer', d => d.classList.contains('on')))) errs.push(`${ctx} etiket çekmecesi açılmadı`);
    await p.keyboard.press('Escape');
  }
  await b.close();
  console.log(JSON.stringify({ loads: n, interactionModes: PERFS.length, errors: errs }, null, 1));
  process.exit(errs.length ? 1 : 0);
})();
