/* Göymen Design Lab — Friday tarzı özgün AI paneli.
   GERÇEK MODEL ÇAĞRISI YOKTUR. Cevaplar betiklidir; sayılar sentetik veriden deterministik hesaplanır.
   AI-D64 ön kontrolü yerel regex ile gösterilir (dış modele yaptırılmaz). Mikrofon açılmaz. */
(function () {
  'use strict';
  var GL = window.GL, F = GL.fmt, D = GL.data, I = GL.icon, esc = GL.esc;
  var STATES = { idle: 'Hazır · betikli demo', listening: 'Dinliyor (simülasyon — mikrofon açılmaz)', thinking: 'Plan hazırlanıyor', querying: 'Okuma araçları çalışıyor', answered: 'Cevap hazır', refused: 'Yerel kontrol reddetti' };

  /* AI-D64 yerel ön kontrolü — demo. Gerçek kontrol backend'de, ana veri eşleşmesiyle yapılır. */
  var GIVEN = ['ahmet', 'mehmet', 'ayşe', 'fatma', 'mustafa', 'ali', 'hüseyin', 'zeynep', 'emine', 'hasan', 'ibrahim', 'murat', 'elif', 'sinan', 'osman', 'yusuf', 'ömer', 'kemal', 'selin', 'burak'];
  GL.aiD64Check = function (text) {
    var t = text.toLocaleLowerCase('tr-TR'), hits = [];
    if (/(\d[\d.,]*)\s*(tl|₺|try|usd|\$|eur|€|lira|bin lira|milyon)/i.test(text) || /(₺|\$|€)\s*\d/.test(text)) hits.push('tutar');
    if (/\b(tr\d{2}[\s\d]{10,})/i.test(text)) hits.push('IBAN');
    if (/[^\s@]+@[^\s@]+\.[^\s@]+/.test(text)) hits.push('e-posta');
    if (/\b\d{10,11}\b/.test(text)) hits.push('kimlik/vergi/telefon no');
    if (/\b(bey|hanım)\b/.test(t) || GIVEN.some(function (g) { return new RegExp('(^|\\s)' + g + '(\\s|$|\\b)', 'u').test(t); })) hits.push('kişi adı');
    return hits;
  };

  var SCRIPTS = [
    {
      m: /sevk|sevkiyat/i, q: 'Bu hafta sevkiyat geçen haftaya göre nasıl?', tools: ['shipping.daily-totals'], ans: function () {
        var s = D.series, cur = s.slice(-7), prev = s.slice(-14, -7);
        var sum = function (a) { return a.reduce(function (t, x) { return t + x.ship; }, 0); };
        var a = sum(cur), b = sum(prev);
        return '<p>Son 7 günde sevk <b class="num">' + F.t(a) + '</b>, önceki 7 gün <b class="num">' + F.t(b) + '</b> (fark <b class="num">%' + F.n1((a - b) / b * 100) + '</b>).</p>' +
          '<table>' + cur.map(function (x) { return '<tr><td>' + F.date(x.d) + '</td><td class="r num">' + F.t(x.ship) + '</td></tr>'; }).join('') + '</table>' +
          '<p class="muted sm">Toplamlar deterministik serviste hesaplanır; model yalnız sonucu sunar.</p>';
      }
    },
    {
      m: /stok|bobin|hrc/i, q: 'HRC 2 mm bobin stoku yarınki planı karşılıyor mu?', tools: ['inventory.stock-positions', 'manufacturing.plan-status'], ans: function () {
        return '<p>Bobin sahasında HRC 2 mm <b class="num">S235JR</b> kalitede <b class="num">3</b> bobin, toplam <b class="num">' + F.t(54320) + '</b>. Yarınki boru hattı 1 planı <b class="num">' + F.t(61800) + '</b> girdi istiyor.</p><p>Eksik <b class="num">' + F.t(7480) + '</b>. S275JR kalitede 3 bobin daha var; kalite ikamesi kararı üretim planlamada (AI karar vermez).</p>';
      }
    },
    {
      m: /onay|bekleyen/i, q: 'Onayımı bekleyen işler neler?', tools: ['work.exception-home'], ans: function () {
        return '<p><b class="num">' + D.kpis.approvals + '</b> iş bekliyor, <b class="num">' + D.kpis.approvalsLate + '</b> tanesi SLA dışında. İlk üçü:</p><table>' + D.approvals.slice(0, 3).map(function (a) { return '<tr><td>' + esc(a[0]) + '</td><td class="r">' + esc(a[2]) + '</td></tr>'; }).join('') + '</table><p class="muted sm">Onay kararı ilgili ekranda sizde kalır.</p>';
      }
    },
    {
      m: /üretim|hat/i, q: 'Bugün hangi hat planın gerisinde?', tools: ['manufacturing.line-output'], ans: function () {
        var behind = D.lines.filter(function (l) { return l[1] < l[2]; });
        return '<p>Planın gerisinde <b class="num">' + behind.length + '</b> hat var:</p><table>' + behind.map(function (l) { return '<tr><td>' + esc(l[0]) + '</td><td class="r num">' + l[1] + ' / ' + l[2] + ' t</td></tr>'; }).join('') + '</table>';
      }
    }
  ];

  var el, msgs, inp, timer = [];
  function setState(s) { el.dataset.state = s; GL.$('#aiState').textContent = STATES[s]; }
  function push(kind, html) { var d = document.createElement('div'); d.className = 'msg ' + kind; d.innerHTML = html; msgs.appendChild(d); msgs.scrollTop = msgs.scrollHeight; return d; }
  function later(fn, ms) { var fast = !GL.motionOn(); timer.push(setTimeout(fn, fast ? 0 : ms)); }
  function clearTimers() { timer.forEach(clearTimeout); timer = []; }

  function ask(text) {
    text = (text || '').trim(); if (!text) return;
    clearTimers();
    push('u', esc(text));
    inp.value = '';
    var hits = GL.aiD64Check(text);
    if (hits.length) {
      setState('refused');
      push('sys', '<b>Bu soru buluta gönderilmez.</b> Yerel ön kontrol şunları buldu: ' + hits.map(esc).join(', ') + '. AI-D64 gereği kişi adı veya tutar içeren sorular şimdilik cevaplanmaz; maske yalnız ek güvenlik ağıdır.<div class="srcs"><span class="chip warn"><i></i>Kontrol: yerel (Lab regex demosu)</span><span class="chip">Dış modele hiçbir şey gitmedi</span></div>');
      return;
    }
    var s = SCRIPTS.filter(function (x) { return x.m.test(text); })[0];
    setState('thinking');
    later(function () {
      if (!s) {
        setState('answered');
        push('a', '<p>Bu demo yalnız dört betikli soruyu tanır (sevkiyat, HRC stok, onaylar, hat üretimi). Gerçek sistemde cevap, izinli okuma araçlarının sonucundan üretilir; araç yoksa asistan "bilmiyorum" der.</p>');
        return;
      }
      setState('querying');
      var tl = push('a', '<div class="muted sm">Okuma araçları:</div>' + s.tools.map(function (t) { return '<div class="sm mono">' + I('check', 12) + ' ' + esc(t) + '</div>'; }).join(''));
      later(function () {
        setState('answered');
        tl.remove();
        push('a', s.ans() + '<div class="srcs">' + s.tools.map(function (t) { return '<span class="chip">' + esc(t) + '</span>'; }).join('') + '<span class="chip ok"><i></i>Sayılar deterministik servisten</span><span class="chip">Sentetik</span></div>');
      }, 900);
    }, 700);
  }

  GL.aiInit = function () {
    el = GL.$('#ai'); msgs = GL.$('#aiMsgs'); inp = GL.$('#aiInput');
    GL.$('#aiSugg').innerHTML = SCRIPTS.map(function (s) { return '<button class="fchip" type="button">' + esc(s.q) + '</button>'; }).join('') + '<button class="fchip" type="button">Ahmet Bey\'in 250.000 TL borcu ne durumda?</button>';
    GL.$('#aiSugg').addEventListener('click', function (e) { var b = e.target.closest('button'); if (b) ask(b.textContent); });
    GL.$('#aiForm').addEventListener('submit', function (e) { e.preventDefault(); ask(inp.value); });
    var wave = GL.$('#aiWave'); wave.innerHTML = Array.apply(null, Array(28)).map(function (_, i) { return '<i style="animation-delay:' + (i * 47 % 600) + 'ms"></i>'; }).join('');
    var ptt = GL.$('#aiPtt');
    function down(e) { e.preventDefault(); ptt.classList.add('on'); ptt.setAttribute('aria-pressed', 'true'); setState('listening'); }
    function up() {
      if (!ptt.classList.contains('on')) return;
      ptt.classList.remove('on'); ptt.setAttribute('aria-pressed', 'false');
      inp.value = SCRIPTS[0].q; push('sys', 'Bas-konuş simülasyonu: konuşma metni yerel STT ile üretilmiş gibi gösterilir. Ses sağlayıcısı kararı açık; Azure seçilmedi.');
      ask(inp.value);
    }
    ptt.addEventListener('pointerdown', down); ptt.addEventListener('pointerup', up); ptt.addEventListener('pointerleave', up);
    ptt.addEventListener('keydown', function (e) { if ((e.key === ' ' || e.key === 'Enter') && !e.repeat) down(e); });
    ptt.addEventListener('keyup', function (e) { if (e.key === ' ' || e.key === 'Enter') up(); });
    GL.$('#aiClose').addEventListener('click', function () { GL.hideLayer('ai'); });
    push('a', '<p>Merhaba. Bu panel <b>betikli bir tasarım prototipidir</b>; hiçbir model çağrılmaz. Önerilerden birini seçin ya da yazın.</p><div class="srcs"><span class="chip warn"><i></i>AI canlıda kapalı başlar</span></div>');
    setState('idle');
  };
})();
