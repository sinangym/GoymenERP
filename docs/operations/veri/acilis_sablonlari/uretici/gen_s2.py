import csv, sys
from openpyxl import Workbook
from openpyxl.comments import Comment
from openpyxl.utils import get_column_letter
from openpyxl.formatting.rule import FormulaRule
from common import *

OUT, KGM = sys.argv[1], sys.argv[2]
EXTRA = 150  # empty rows per sheet for additions

COLS = [  # key, title, width
    ("tut", "Tut? *\n(E/H)", 7), ("grp", "Kod grubu", 8), ("fam", "Aile *", 30), ("kind", "Kesit türü (sistem) *", 18),
    ("t", "Kalınlık mm", 9), ("w", "En / kenar mm", 9), ("h", "Yükseklik mm", 9), ("d", "Dış çap / tel çapı mm", 10),
    ("wall", "Et mm", 7), ("mesh", "Göz aralığı mm", 9), ("ser", "Profil serisi", 8), ("size", "Profil ölçüsü", 8),
    ("len", "Boy mm\n(ölçü boyu; boru/kutuda standart boy)", 12), ("grade", "Kalite", 11), ("coat", "Kaplama", 12), ("coatcls", "Kaplama sınıfı / renk\n(boyalı ERW'de yüzey)", 16),
    ("name", "Önerilen ürün adı", 44), ("stock", "Stok birimi", 10), ("sales", "Varsayılan satış birimi *", 10),
    ("kgm", "kg/m (bilgi, karta girilmez)", 10), ("kgsrc", "kg/m kaynağı", 26), ("gtip", "GTİP\n(müşavir teyit eder)", 14),
    ("mikro", "Mikro stok kodu\n(birden çok satırda olabilir)", 16), ("note", "Not", 30), ("chk", "Kontrol (formül)", 50), ("key", "anahtar", 6),
]
CI = {k: i + 1 for i, (k, _, _) in enumerate(COLS)}
L = {k: get_column_letter(i) for k, i in CI.items()}

# Backend ProductDimensionShape.Rules (R = zorunlu, O = isteğe bağlı, F = yasak), yalnız bu dosyada kullanılan kesit türleri.
# Sıra: kalınlık, en, boy (LengthMm), yükseklik, çap, et, göz aralığı, profil (seri + ölçü), yüzey (SurfaceFinish).
SHAPE_FIELDS = ["t", "w", "len", "h", "d", "wall", "mesh", "prof", "surf"]
SHAPE = {
    "Sheet": "RRRFFFFFF", "Coil": "RRFFFFFFF", "RoundTube": "FFFFRRFFF", "EqualAngle": "RROFFFFFF", "UnequalAngle": "RRORFFFFF",
    "FlatBar": "RROFFFFFF", "SquareBar": "FROFFFFFF", "StructuralProfile": "FFOFFFFRF", "Rebar": "FFOFRFFFF",
    "WeldedMesh": "FRRFRFRFF", "ErwTube": "FFFFRRFFF", "PaintedErwTube": "FFFFRRFFR", "ErwProfile": "FRFRFRFFF",
    "PaintedErwProfile": "FRFRFRFFR",
}
# Boru ve kutu profilde "Boy" kolonu standart boy kart alanıdır (KIM-D70), ölçü satırındaki LengthMm değildir.
STD_LEN_KINDS = ["ErwTube", "RoundTube", "PaintedErwTube", "ErwProfile", "PaintedErwProfile"]
# Yüzey (SurfaceFinish) yalnız boyalı ERW'de "Kaplama sınıfı / renk" kolonudur; diğer kesitlerde kaplama sınıfı kart özelliğidir.
SURFACE_KINDS = [k for k, v in SHAPE.items() if v[8] != "F"]
COL_OF = {"t": ["t"], "w": ["w"], "len": ["len"], "h": ["h"], "d": ["d"], "wall": ["wall"], "mesh": ["mesh"], "prof": ["ser", "size"], "surf": ["coatcls"]}


def presence(kind, col):
    """R/O/F of a template column for a section kind ('-' = hurda/hizmet: no measure)."""
    if kind == "-":
        return "F" if col in ("t", "w", "len", "h", "d", "wall", "mesh", "ser", "size") else "O"
    if col == "len" and kind in STD_LEN_KINDS:
        return "O"  # standart boy kart alanı
    if col == "coatcls" and kind not in SURFACE_KINDS:
        return "O"  # kaplama sınıfı kart özelliği
    field = next(f for f, cols in COL_OF.items() if col in cols)
    return SHAPE[kind][SHAPE_FIELDS.index(field)]


REQ = {k: [c for c in ["t", "w", "h", "d", "wall", "mesh", "ser", "size", "len", "coatcls"] if presence(k, c) == "R"] for k in SHAPE}
REQ["-"] = []
NUM = ["t", "w", "h", "d", "wall", "mesh", "len"]
PROFILE_SERIES = ["UPN", "NPI", "IPE", "HEA", "HEB", "HEM"]  # ProductProfileSeriesV1.All
PROFILE_SIZE_MAX = 16  # ProductDimensionInputLimitsV1.ProfileSizeMaximumLength
SURFACE_MAX = 200  # ProductDimensionInputLimitsV1.SurfaceFinishMaximumLength

GRADES_HR = ["S235JR", "S275JR", "S355J2+N"]
APPROVED_GRADES = ["S235JR", "S275JR", "S355JR", "S355J2+N", "DD11", "DD12", "DC01", "DC03", "DC04", "DX51D", "B500C", "B500A", "S235JRH"]
COATS = ["Kaplamasız", "Galvaniz", "Boyalı", "Antipas astar"]
COAT_CLS = ["Z40", "Z50", "Z60", "Z100", "Z140", "Z275", "Z100 + RAL 9002", "Z100 + RAL 3009", "Z100 + RAL 7016", "Z100 + RAL 9006",
            "Z100 + RAL 9010", "Z100 + RAL 5010", "Z100 + RAL 8017", "Antipas astar", "Nervürlü", "Profilli"]
SALES_UNITS = ["kg", "adet", "t", "m", "saat", "sefer"]


def fmt(x):
    s = ("%.3f" % x).rstrip("0").rstrip(".")
    return s.replace(".", ",")


rows = {g: [] for g in ["SAC", "BRP", "HAD", "INS", "HRD", "HZM"]}


def add(g, **kw):
    r = {"tut": "E", "grp": g, "sales": "kg"}
    r.update(kw)
    rows[g].append(r)


# ---------------- SAC
HR_THIN = [1.0, 1.2, 1.25, 1.3, 1.4, 1.5, 1.7, 1.8, 1.9]
HR_COIL = HR_THIN + [2.0, 2.5, 3, 4, 5, 6, 8, 10, 12, 16]
def hr_grades(t):
    return ["S235JR"] if t < 2.0 else GRADES_HR
for t in HR_COIL:
    widths = [1000, 1250, 1500] + ([700, 800, 900] if t <= 2.0 else []) + ([2000] if t >= 3 else [])
    for w in sorted(widths):
        for gr in hr_grades(t):
            note = "2000 mm en: aday (Türkiye üretimi doğrulanacak)" if w == 2000 else ""
            add("SAC", fam="Sıcak Haddelenmiş Rulo Sac", kind="Coil", t=t, w=w, grade=gr, coat="Kaplamasız", stock="kg",
                name=f"SICAK RULO {fmt(t)}x{w} {gr}", note=note)
HR_SHEET = HR_THIN + [2.0, 2.5, 3, 4, 5, 6, 8, 10, 12, 15, 20, 25, 30, 35, 40, 45, 50, 60, 70, 80, 100]
for t in HR_SHEET:
    plates = [(1000, 2000), (1250, 2500), (1500, 3000)] if t <= 6 else ([(1500, 3000), (1500, 6000), (2000, 6000)] if t <= 20 else [(1500, 6000), (2000, 6000), (2500, 6000)])
    for (w, l) in plates:
        for gr in hr_grades(t):
            note = "Kalın levha: aday" if t >= 25 else ""
            add("SAC", fam="Sıcak Haddelenmiş Kesilmiş Sac/Levha", kind="Sheet", t=t, w=w, len=l, grade=gr, coat="Kaplamasız",
                stock="kg + adet", name=f"SICAK SAC {fmt(t)}x{w}x{l} {gr}", note=note)
CR = [0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0, 1.2, 1.5, 2.0, 2.5, 3.0]
GALV_T = [0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0, 1.2, 1.5, 2.0]
PAINT_T = [0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0]
ZS = ["Z40", "Z50", "Z60", "Z100", "Z275"]
RALS = ["9002", "3009", "7016", "9006"]
PL_CR = [(1000, 2000), (1250, 2500), (1500, 3000)]
for t in CR:
    for w in (1000, 1250):
        add("SAC", fam="Soğuk Haddelenmiş Rulo Sac", kind="Coil", t=t, w=w, grade="DC01", coat="Kaplamasız", stock="kg", name=f"SOĞUK RULO {fmt(t)}x{w} DC01")
    for (w, l) in PL_CR:
        add("SAC", fam="Soğuk Haddelenmiş Kesilmiş Sac", kind="Sheet", t=t, w=w, len=l, grade="DC01", coat="Kaplamasız", stock="kg + adet", name=f"SOĞUK SAC {fmt(t)}x{w}x{l} DC01")
for z in ZS:
    for t in GALV_T:
        for w in (1000, 1250):
            add("SAC", fam="Soğuk Haddelenmiş Rulo Sac", kind="Coil", t=t, w=w, grade="DX51D", coat="Galvaniz", coatcls=z, stock="kg", name=f"GALVANİZ RULO {fmt(t)}x{w} DX51D {z}")
        for (w, l) in PL_CR:
            add("SAC", fam="Soğuk Haddelenmiş Kesilmiş Sac", kind="Sheet", t=t, w=w, len=l, grade="DX51D", coat="Galvaniz", coatcls=z, stock="kg + adet", name=f"GALVANİZ SAC {fmt(t)}x{w}x{l} DX51D {z}")
for ral in RALS:
    for t in PAINT_T:
        for w in (1000, 1250):
            add("SAC", fam="Soğuk Haddelenmiş Rulo Sac", kind="Coil", t=t, w=w, grade="DX51D", coat="Boyalı", coatcls=f"Z100 + RAL {ral}", stock="kg", name=f"BOYALI RULO {fmt(t)}x{w} DX51D Z100 RAL {ral}")
        for (w, l) in [(1000, 2000), (1250, 2500)]:
            add("SAC", fam="Soğuk Haddelenmiş Kesilmiş Sac", kind="Sheet", t=t, w=w, len=l, grade="DX51D", coat="Boyalı", coatcls=f"Z100 + RAL {ral}", stock="kg + adet", name=f"BOYALI SAC {fmt(t)}x{w}x{l} DX51D Z100 RAL {ral}")
BANDW = [40, 50, 60, 80, 100, 120, 150, 200, 250, 300]
for t in [1.0, 1.2, 1.5, 2.0, 2.5, 3.0, 4.0, 5.0]:
    for w in BANDW:
        for gr in hr_grades(t):
            add("SAC", fam="Sıcak Haddelenmiş Dilinmiş Bant", kind="Coil", t=t, w=w, grade=gr, coat="Kaplamasız", stock="kg", name=f"SICAK BANT {fmt(t)}x{w} {gr}")
for t in [1.0, 1.2, 1.5, 2.0, 2.5, 3.0]:
    for w in BANDW:
        add("SAC", fam="Soğuk Haddelenmiş Dilinmiş Bant", kind="Coil", t=t, w=w, grade="DC01", coat="Kaplamasız", stock="kg", name=f"SOĞUK BANT {fmt(t)}x{w} DC01")

# ---------------- BRP
src = "kg/m başlangıç tablosu v1 (formül EN 10219-2 / EN 10255, 7,85; aday)"
for r in csv.DictReader(open(KGM, encoding="utf-8")):
    g = r["Group"]
    w = float(r["OuterWidthMm"]) if r["OuterWidthMm"] else None
    h = float(r["OuterHeightMm"]) if r["OuterHeightMm"] else None
    d = float(r["OuterDiameterMm"]) if r["OuterDiameterMm"] else None
    wall = float(r["WallMm"]); kgm = float(r["KgPerM"])
    common = dict(len=6000, grade="S235JRH", stock="kg + adet", kgm=kgm, kgsrc=src)
    if g in ("SHS_ERW", "RHS_ERW"):
        fam = "Kare Kutu Profil (ERW)" if g == "SHS_ERW" else "Dikdörtgen Kutu Profil (ERW)"
        add("BRP", fam=fam, kind="ErwProfile", w=w, h=h, wall=wall, coat="Kaplamasız", name=f"KUTU PROFİL {fmt(w)}x{fmt(h)}x{fmt(wall)} 6 M", **common)
    elif g in ("SHS_ERW_PAINTED", "RHS_ERW_PAINTED"):
        fam = "Kare Kutu Profil (ERW)" if g.startswith("SHS") else "Dikdörtgen Kutu Profil (ERW)"
        add("BRP", fam=fam, kind="PaintedErwProfile", w=w, h=h, wall=wall, coat="Antipas astar", coatcls="Antipas astar", name=f"BOYALI KUTU PROFİL {fmt(w)}x{fmt(h)}x{fmt(wall)} ANTİPAS 6 M", **common)
    elif g == "CHS_ERW":
        add("BRP", fam="ERW Yuvarlak Boru", kind="ErwTube", d=d, wall=wall, coat="Kaplamasız", name=f"BORU Ø{fmt(d)}x{fmt(wall)} 6 M", **common)
    else:
        ser = g[-1]
        d69 = "KIM-D69'a ek, Sinan 6 Aralık 2026 cevabı; karar kaydı bekliyor"
        add("BRP", fam="Su/Doğalgaz Borusu (EN 10255)", kind="RoundTube", d=d, wall=wall, coat="Kaplamasız", name=f"SU BORUSU EN10255-{ser} Ø{fmt(d)}x{fmt(wall)} 6 M",
            note=d69 + ("; " + r["Note"] if "doğrulanacak" in r["Note"] else ""), **common)

# ---------------- HAD (EN 10365 nominal kg/m; aday, doğrulanacak)
PROF = {
    "HEA": dict(zip([100, 120, 140, 160, 180, 200, 220, 240, 260, 280, 300, 320, 340, 360, 400],
                    [16.7, 19.9, 24.7, 30.4, 35.5, 42.3, 50.5, 60.3, 68.2, 76.4, 88.3, 97.6, 105, 112, 125])),
    "HEB": dict(zip([100, 120, 140, 160, 180, 200, 220, 240, 260, 280, 300, 320, 340, 360, 400],
                    [20.4, 26.7, 33.7, 42.6, 51.2, 61.3, 71.5, 83.2, 93.0, 103, 117, 127, 134, 142, 155])),
    "IPE": dict(zip([80, 100, 120, 140, 160, 180, 200, 220, 240, 270, 300, 330, 360, 400],
                    [6.0, 8.1, 10.4, 12.9, 15.8, 18.8, 22.4, 26.2, 30.7, 36.1, 42.2, 49.1, 57.1, 66.3])),
    "UPN": dict(zip([80, 100, 120, 140, 160, 180, 200, 220, 240, 260, 280, 300],
                    [8.64, 10.6, 13.4, 16.0, 18.8, 22.0, 25.3, 29.4, 33.2, 37.9, 41.8, 46.2])),
    "NPI": dict(zip([80, 100, 120, 140, 160, 180, 200, 220, 240, 260, 280, 300],
                    [5.94, 8.34, 11.1, 14.3, 17.9, 21.9, 26.2, 31.1, 36.2, 41.9, 47.9, 54.2])),
}
FAMN = {"HEA": "HEA Profil", "HEB": "HEB Profil", "IPE": "IPE Profil", "UPN": "NPU (UPN) Profil", "NPI": "NPI Profil"}
for ser, tbl in PROF.items():
    for size, kgm in tbl.items():
        for l in (12000, 6000):
            for gr in GRADES_HR:
                disp = "NPU" if ser == "UPN" else ser
                add("HAD", fam=FAMN[ser], kind="StructuralProfile", ser=ser, size=str(size), len=l, grade=gr, coat="Kaplamasız", stock="kg + adet",
                    kgm=kgm, kgsrc="EN 10365 nominal tablo değeri (aday, doğrulanacak)", name=f"{disp} {size} {l // 1000} M {gr}",
                    note="Sistem NPU'yu UPN serisi olarak yazar" if ser == "UPN" else "")
EQ = [(20, 3), (25, 3), (25, 4), (30, 3), (30, 4), (35, 4), (40, 4), (40, 5), (45, 5), (50, 5), (50, 6), (60, 6), (65, 7), (70, 7), (75, 8), (80, 8), (90, 9), (100, 10), (120, 12)]
for a, t in EQ:
    kgm = round(t * (2 * a - t) * 7.85e-3, 3)
    add("HAD", fam="Eşit Kollu Köşebent", kind="EqualAngle", t=t, w=a, len=6000, grade="S235JR", coat="Kaplamasız", stock="kg + adet", kgm=kgm,
        kgsrc="Formül t(2a−t)×7,85 (köşe yarıçapı hariç; EN 10056 ile doğrulanacak)", name=f"KÖŞEBENT {a}x{a}x{t} 6 M")
for a, b, t in [(60, 40, 5), (75, 50, 6), (100, 50, 6), (100, 65, 7)]:
    kgm = round(t * (a + b - t) * 7.85e-3, 3)
    add("HAD", fam="Farklı Kollu Köşebent", kind="UnequalAngle", t=t, w=a, h=b, len=6000, grade="S235JR", coat="Kaplamasız", stock="kg + adet", kgm=kgm,
        kgsrc="Formül t(a+b−t)×7,85 (köşe yarıçapı hariç; EN 10056 ile doğrulanacak)", name=f"KÖŞEBENT {a}x{b}x{t} 6 M",
        note="Sistemde yükseklik = kısa kol (kural yorumu ana oturumda doğrulanacak)")
for w in [20, 25, 30, 40, 50, 60, 70, 80, 100]:
    for t in [3, 4, 5, 6, 8, 10]:
        if t <= w:
            add("HAD", fam="Lama / Silme", kind="FlatBar", t=t, w=w, len=6000, grade="S235JR", coat="Kaplamasız", stock="kg + adet",
                kgm=round(w * t * 7.85e-3, 3), kgsrc="Formül en×kalınlık×7,85", name=f"LAMA {w}x{t} 6 M")
for a in [10, 12, 14, 16, 18, 20, 22, 25, 30, 35, 40]:
    add("HAD", fam="Kare Demir", kind="SquareBar", w=a, len=6000, grade="S235JR", coat="Kaplamasız", stock="kg + adet",
        kgm=round(a * a * 7.85e-3, 3), kgsrc="Formül a²×7,85", name=f"KARE DEMİR {a}x{a} 6 M")

# ---------------- INS
for dmm in [8, 10, 12, 14, 16, 18, 20, 22, 25, 28, 32]:
    add("INS", fam="Nervürlü İnşaat Demiri (Düz Boy)", kind="Rebar", d=dmm, len=12000, grade="B500C", stock="kg + adet",
        kgm=round(dmm * dmm * 0.0061654, 3), kgsrc="TS 708 nominal (d²×π/4×7,85)", name=f"İNŞAAT DEMİRİ Ø{dmm} 12 M B500C")
MESH = [("Q131", 5.0, 150), ("Q158", 5.5, 150), ("Q188", 6.0, 150), ("Q221", 6.5, 150), ("Q257", 7.0, 150),
        ("R131", 5.0, 150), ("R158", 5.5, 150), ("R188", 6.0, 150), ("R221", 6.5, 150), ("R257", 7.0, 150)]
import math
for tip, dd, sp in MESH:
    if tip.startswith("Q"):
        kgl = round((15 * 5.0 + 33 * 2.15) * (math.pi / 4) * dd * dd * 7.85e-3, 2)
        src = f"kg/levha ≈ {fmt(kgl)} (TS 4559 yöntemi: 15 boyuna + 33 enine çubuk; Q131 22,50 ve Q188 32,40 üretici kataloğuyla aynı); aday, ana veri yetkilisi onaylar (KIM-D96/D107)"
    else:
        src = "R tipi enine tel çapı/aralığı bulunamadı; TS 4559 tablosuyla doğrulanacak, onaylanana kadar kg↔adet bloklu (KIM-D107)"
    add("INS", fam="Çelik Hasır", kind="WeldedMesh", d=dd, mesh=sp, w=2150, len=5000, grade="B500A", coat="Kaplamasız", coatcls="Nervürlü", stock="kg + adet",
        kgsrc=src, name=f"ÇELİK HASIR {tip} 2150x5000 B500A",
        note=("R tipi: enine tel/aralık ayrı alan sistemde yok (ana oturuma iletildi); " if tip.startswith("R") else "") + "Tel çapı ve aralık TS 4559 ile doğrulanacak; yüzey listesi sertifikayla (KIM-D99)")

# ---------------- HRD / HZM
for n in ["Sac Kırpıntı Hurdası", "Boru/Profil Hurdası", "Dilme Kenar (Çapak) Hurdası", "Karışık Çelik Hurda"]:
    add("HRD", fam="Hurda", kind="-", stock="kg", name=n.upper(), note="Kalem tipi: Hurda (Scrap)")
for n, u in [("Fason Dilme", "t"), ("Fason Boy Kesme", "t"), ("Fason Boyama", "t"), ("Nakliye", "sefer"), ("Vinç/Forklift Hizmeti", "saat"), ("Kantar Tartımı", "adet")]:
    add("HZM", fam="Hizmet", kind="-", stock=u, sales=u, name=n.upper(),
        note="Kalem tipi: Hizmet (Service)" + ("; 'sefer' birimi sistemde henüz yok (ana oturuma iletildi)" if u == "sefer" else ""))

# ================= workbook
wb = Workbook()
ws = wb.active
ws.title = "Nasil_Doldurulur"
counts = {g: len(v) for g, v in rows.items()}
lines = [
    "Bu dosya ilk canlı kullanım için standart ürün kartlarının hazırlık listesidir (KAPANIS_PLANI İP-24, S-2). Standart kartlar burada hazırlanır; özel ölçüler sonra yetki sahibi rol tarafından kartta tek tek açılır (Sinan, 6 Aralık 2026; karar kaydı bekliyor).",
    "Her satır bir ürün kartıdır. 'Tut?' sütununda E = kart açılsın, H = açılmasın. Satırlar aday olarak 'E' ile gelir; tutulmayanları H yapın, eksik ölçüleri sekmenin altındaki boş satırlara ekleyin.",
    "Ürün kodu sistem tarafından verilir (SAC-1, BRP-1 …; DEC-PRD-004). Bu dosyada kod yazılmaz; 'Kod grubu' sütunu hangi ön ekle açılacağını gösterir (KIM-D89/D106/D108).",
    f"Satır sayıları: SAC {counts['SAC']} · BRP {counts['BRP']} · HAD {counts['HAD']} · INS {counts['INS']} · HRD {counts['HRD']} · HZM {counts['HZM']}.",
    "",
    "## Sütunlar ve sistemdeki kuralları",
    "• Kesit türü: sistemin ölçü kuralını seçer (ürün ebat satırı). Zorunlu ölçüler kesit türüne göre denetlenir: sac = kalınlık+en+boy; rulo/bant = kalınlık+en (boy yok); boru = dış çap+et (2×et ≤ çap); kutu profil = en+yükseklik+et (2×et ≤ kenar); boyalı boru/profil ayrıca yüzey; eşit köşebent = kalınlık+en (kalınlık < en); farklı kollu ayrıca yükseklik (kalınlık < yükseklik); lama = kalınlık+en (kalınlık ≤ en); kare = kenar; hadde profili = seri+ölçü; inşaat demiri = çap; hasır = tel çapı+göz aralığı+en+boy (tel < göz).",
    "• Kesit türünde olmayan ölçü boş kalır; doluysa sistem ölçü satırını reddeder (ör. sacta çap, boruda kalınlık). Kontrol bunu kesit türüne göre denetler.",
    "• Profil serisi yalnız UPN, NPI, IPE, HEA, HEB veya HEM (NPU, UPN olarak yazılır). Profil ölçüsü en çok 16 karakter; yalnız büyük harf, rakam ve nokta (ör. 200, 100A, 22.5).",
    "• 'Boy mm' kolonunun iki anlamı: sac, hasır, köşebent, lama, kare, hadde profili ve inşaat demirinde ölçü satırının boyudur (LengthMm). Boru ve kutu profilde (ERW boru, yuvarlak boru, kutu profil ve boyalıları) standart boy kart alanıdır (KIM-D70); bu kesitlerde ölçü satırında boy yoktur, değer ölçü satırına yazılmaz. Rulo/bantta boş kalır.",
    "• 'Kaplama sınıfı / renk' kolonunun iki anlamı: boyalı ERW boru ve kutu profilde sistemin yüzey alanıdır (SurfaceFinish; zorunlu, en çok 200 karakter, baş/son boşluksuz). Diğer kesitlerde kaplama sınıfı (Z değeri, RAL rengi) kart özelliğidir; ölçü satırına yazılmaz. İnşaat demirinde kaplama alanı yoktur, Kaplama ve kaplama sınıfı boş kalır (KIM-D69).",
    "• Ölçüler mm, sıfırdan büyük, en çok 3 ondalık (fazlası sistemde yuvarlanmaz, reddedilir).",
    "• Kalite: Degerler sekmesindeki onaylı listeden (KIM-D71). Standart kartlar: sıcak S235JR/S275JR/S355J2+N (2 mm altı ince sıcakta yalnız S235JR); soğuk DC01; galvaniz ve boyalı DX51D; inşaat demiri B500C; hasır B500A; profil/köşebent/lama/kare S235JR (profilde üç kalite); boru ve kutu profil S235JRH (Sinan, 6 Aralık 2026; karar kaydı bekliyor).",
    "• Kalite ve kaplama kart alanıdır: aynı ölçünün farklı kalite veya kaplaması ayrı karttır. Aynı aile+ölçü+kalite+kaplama+boy iki kez 'E' ise Kontrol 'mükerrer' der (URN-D25).",
    "• Galvaniz: Z40 · Z50 · Z60 · Z100 · Z275 standart, Z140 aday. Boyalı: Z100 altlık üzerine RAL 9002, 3009, 7016, 9006 standart (diğer renkler talep gelince). Boyalı boru/profil: antipas astar.",
    "• Varsayılan satış birimi: ön değer kg; adetle satılan üründe 'adet' seçin (KIM-D94). Sipariş satırında değiştirilebilir. Stok kg + adet tutulan ailelerde (uzun ürün, boru/profil, kesilmiş sac, hasır) iki miktar birlikte izlenir (KIM-D66).",
    "• Su/doğalgaz borusu (EN 10255) ailesi KIM-D69'un 19 ailesinde yoktur; 31 ölçünün standart kartlara girmesi KIM-D69'a ek, Sinan 6 Aralık 2026 cevabıdır; karar kaydı bekliyor. Bu satırların Not sütununda aynı işaret vardır.",
    "• kg/m bilgi amaçlıdır; karta elle girilmez (URN-D16). Tablo içe aktarılır ve ana veri yetkilisi onaylar. Boru/kutu değerleri kg/m başlangıç tablosundan; profil EN 10365 nominal; köşebent, lama, kare ve inşaat demiri formülle; hepsi 'aday, doğrulanacak'. Hasırda Q tiplerinin kg/levha değeri TS 4559 yöntemiyle (15+33 çubuk) hesaplanıp aday yazıldı; R tipleri doğrulanana kadar boş. Onaylanana kadar kg↔adet dönüşümü bloklu kalır (KIM-D96/D107).",
    "• GTİP: kartta tutulur, mali/gümrük müşaviri teyit eder; ERP kod listesi seçmez (KIM-D87). Bilmiyorsanız boş bırakın.",
    "• Mikro stok kodu: bir Mikro kodu birden çok ERP kartına düşebilir (KIM-D90); aynı kod birden çok satırda olabilir. Açılış sayımı ve maliyet (KIM-D100) bu eşlemeyle yapılır. Bugünkü stok açılış biçimi ürünü yalnız Mikro koduyla bulur (bir eski kod tek karta bağlanır); birden çok karta düşen kodların sayımı ERP ürün kodu kolonu eklenince yüklenir.",
    "• Standart boy: profil 12 m ve 6 m; köşebent, lama, kare, boru/kutu 6 m; inşaat demiri 12 m; hasır levha 2150×5000 (KIM-D70, KIM-D97). Özel boylar için 'serbest boy' kartı açılmaz; her özel boy yetkili rol tarafından ayrı kart olarak açılır (Sinan, 6 Aralık 2026 — KIM-D70'in serbest boy hükmünü değiştirir; karar kaydı bekliyor).",
    "",
    "## Sistemde henüz olmayanlar (ana geliştirme oturumuna iletilecek)",
    "Bugünkü sistemde yalnız SAC kod grubu ve 5 sac ailesi var; BRP/INS/HAD/HRD/HZM grupları, 14 yeni aile + çelik hasır, GTİP alanı, standart boy alanı, 'sefer' birimi, tekil olmayan Mikro stok kodu alanı, hasırda R tipi için ayrı enine tel/aralık ve ürün içe aktarımında aile/ölçü/kalite kolonları yok. Bu dosya kararlara göre hazırlandı; içe aktarma bu alanlar sisteme eklendikçe yapılır.",
    "",
    "## Uygulama ayrıntıları (geri alınabilir; karar değildir)",
    "• Ürün adı biçimi (ör. 'SICAK SAC 3x1500x3000 S235JR'). • 2000 mm sıcak rulo eni 3 mm ve üstü için aday (üretici tablosu bulunamadı). • Kalın levha plaka ölçüleri (1500/2000/2500×6000) aday. • Köşebent kg/m köşe yarıçapı hariç formülle; EN 10056 değeriyle değiştirilecek. • Hasır tel çapları standart seriden okundu; TS 4559 ile doğrulanacak.",
    "",
    "Renkler: Mavi = zorunlu · Gri = formül/bilgi · Kırmızı = sistem reddeder veya kararlara aykırı · Sarı satır = SENTETIK örnek (her sekmenin 2. satırı; kontrol edilmez).",
]
text_sheet(ws, "S-2 Ürün Kartı Hazırlık Listesi (GDC) — nasıl doldurulur", lines)

wl = wb.create_sheet("Degerler")
heads = [("Kalite", 14), ("Onaylı?", 9), ("Kaplama", 14), ("Kaplama sınıfı / renk (boyalı ERW'de yüzey)", 26), ("Durum", 10), ("Birim", 8), ("Kesit türü", 18), ("Tut", 5)]
for i, (h, wdt) in enumerate(heads, start=1):
    c = wl.cell(1, i, h); c.font = HEAD; c.fill = HEAD_FILL
    wl.column_dimensions[get_column_letter(i)].width = wdt
for i, g in enumerate(APPROVED_GRADES, start=2):
    wl.cell(i, 1, g); wl.cell(i, 2, "Onaylı")
for i, c in enumerate(COATS, start=2):
    wl.cell(i, 3, c)
for i, c in enumerate(COAT_CLS, start=2):
    wl.cell(i, 4, c); wl.cell(i, 5, "Aday" if c in ("Z140", "Z100 + RAL 9010", "Z100 + RAL 5010", "Z100 + RAL 8017", "Nervürlü", "Profilli") else "Standart")
for i, u in enumerate(SALES_UNITS, start=2):
    wl.cell(i, 6, u)
for i, k in enumerate(list(REQ.keys()), start=2):
    wl.cell(i, 7, k)
for i, k in enumerate(["E", "H"], start=2):
    wl.cell(i, 8, k)
for r in wl.iter_rows(min_row=2):
    for c in r:
        c.font = BASE
wl.cell(len(COAT_CLS) + 4, 3, "KIM-D71: değer listeleri satış/üretim sorumlusunca işaretlenir; 'Onaylı/Standart' olanlar kullanılabilir, 'Aday' olanlar Sinan onayı bekler.").font = BASE
LIST = {
    "grade": f"=Degerler!$A$2:$A${len(APPROVED_GRADES) + 1}", "coat": f"=Degerler!$C$2:$C${len(COATS) + 1}",
    "coatcls": f"=Degerler!$D$2:$D${len(COAT_CLS) + 1}", "sales": f"=Degerler!$F$2:$F${len(SALES_UNITS) + 1}",
    "kind": f"=Degerler!$G$2:$G${len(REQ) + 1}", "tut": "=Degerler!$H$2:$H$3",
}

SHEETS = {
    "SAC": ("SAC — Sac, rulo, bant (galvaniz/boyalı dahil)", ["t", "w", "len", "grade", "coat", "coatcls"]),
    "BRP": ("BRP — Boru ve kutu profil", ["w", "h", "d", "wall", "len", "grade", "coat", "coatcls", "kgm", "kgsrc"]),
    "HAD": ("HAD — Hadde profili, köşebent, lama, kare", ["t", "w", "h", "ser", "size", "len", "grade", "coat", "kgm", "kgsrc"]),
    "INS": ("INS — İnşaat demiri ve çelik hasır", ["d", "mesh", "w", "len", "grade", "coat", "coatcls", "kgm", "kgsrc"]),
    "HRD": ("HRD — Hurda", []),
    "HZM": ("HZM — Hizmet", []),
}
ALWAYS = ["tut", "grp", "fam", "kind", "name", "stock", "sales", "gtip", "mikro", "note", "chk"]
EXAMPLE = {"SAC": dict(fam="SENTETIK Örnek Aile", kind="Sheet", t=1.5, w=1000, len=2000, grade="S235JR", coat="Kaplamasız", name="SENTETIK ÖRNEK SAC", stock="kg + adet")}

SERIES_ARR = "{" + ",".join(f'"{x}"' for x in PROFILE_SERIES) + "}"
POS_ARR = "{" + ",".join(str(n) for n in range(1, PROFILE_SIZE_MAX + 1)) + "}"
SIZE_CHARS = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789."
TRN_ALL = {"t": "Kalınlık", "w": "En", "h": "Yükseklik", "d": "Çap", "wall": "Et", "mesh": "Göz aralığı", "ser": "Profil serisi",
           "size": "Profil ölçüsü", "len": "Boy", "coatcls": "Yüzey"}


def forbidden_checks(kind, i):
    out = []
    for c in ["t", "w", "h", "d", "wall", "mesh", "ser", "size", "len", "coatcls"]:
        kinds = [k for k in list(SHAPE) + ["-"] if presence(k, c) == "F"]
        if not kinds:
            continue
        cond = "OR(" + ",".join(f'{kind}="{k}"' for k in kinds) + ")"
        out.append(f'IF(AND({cond},{L[c]}{i}<>""),"{TRN_ALL[c]}: bu kesit türünde boş kalır; ","")')
    return out


for g, (title, used) in SHEETS.items():
    s = wb.create_sheet(g)
    visible = set(ALWAYS + used)
    header(s, 1, [(t, wdt, "calc" if k in ("chk", "key", "kgm", "kgsrc", "grp") else ("req" if k in ("tut", "fam", "kind", "sales") else "opt")) for k, t, wdt in COLS])
    s[f"{L['len']}1"].comment = Comment(
        "İki anlam. Sac, hasır, köşebent, lama, kare, hadde profili ve inşaat demirinde ölçü satırının boyu (LengthMm). "
        "Boru ve kutu profilde (ErwTube, RoundTube, PaintedErwTube, ErwProfile, PaintedErwProfile) standart boy kart alanı (KIM-D70); "
        "bu kesitlerde ölçü satırında boy yoktur. Rulo/bantta (Coil) boş.", "Göymen ERP")
    s[f"{L['coatcls']}1"].comment = Comment(
        "İki anlam. Boyalı ERW boru/profilde (PaintedErwTube, PaintedErwProfile) sistemin yüzey alanı (SurfaceFinish; zorunlu, en çok 200 karakter). "
        "Diğer kesitlerde kaplama sınıfı / renk kart özelliğidir, ölçü satırına yazılmaz. İnşaat demirinde boş (KIM-D69).", "Göymen ERP")
    for k, _, _ in COLS:
        if k not in visible or k == "key":
            s.column_dimensions[L[k]].hidden = True
    data = rows[g]
    first, last = 3, 3 + len(data) + EXTRA - 1
    style_body(s, 2, last, [(t, wdt, "calc" if k in ("chk", "key", "kgm", "kgsrc", "grp") else ("req" if k in ("tut", "fam", "kind", "sales") else "opt")) for k, t, wdt in COLS])
    ex = dict(tut="E", grp=g, sales="kg", fam="SENTETIK Örnek", kind="-", name="SENTETIK ÖRNEK SATIR — gerçek kart değil", note="SENTETIK")
    for k, v in ex.items():
        s[f"{L[k]}2"] = v
    example_row(s, 2, len(COLS))
    s[f"{L['chk']}2"] = "Örnek satır kontrol edilmez"
    for i, r in enumerate(data, start=first):
        for k, v in r.items():
            s[f"{L[k]}{i}"] = v
    for i in range(first, last + 1):
        if i >= first + len(data):
            s[f"{L['grp']}{i}"] = g
        keyparts = "&\"|\"&".join(f"{L[k]}{i}" for k in ["fam", "kind", "t", "w", "h", "d", "wall", "mesh", "ser", "size", "len", "grade", "coat", "coatcls"])
        s[f"{L['key']}{i}"] = f"=IF({L['fam']}{i}=\"\",\"\",{keyparts}&IF(OR({L['kind']}{i}=\"-\",{L['kind']}{i}=\"WeldedMesh\"),\"|\"&{L['name']}{i},\"\"))"
        kind = f"{L['kind']}{i}"
        def need(k):
            kinds = [kk for kk, req in REQ.items() if k in req]
            return "OR(" + ",".join(f'{kind}="{kk}"' for kk in kinds) + ")"
        checks = [
            f'IF(AND({L["tut"]}{i}<>"E",{L["tut"]}{i}<>"H"),"Tut? E veya H olmalı; ","")',
            f'IF({L["fam"]}{i}="","Aile zorunlu; ","")',
            f'IF(COUNTIF(Degerler!$G$2:$G${len(REQ) + 1},{kind})=0,"Kesit türü listede yok; ","")',
        ]
        for k in ["t", "w", "h", "d", "wall", "mesh", "len", "coatcls", "ser", "size"]:
            if any(k in req for req in REQ.values()):
                checks.append(f'IF(AND({need(k)},{L[k]}{i}=""),"{dict((c[0], c[1]) for c in COLS)[k].split(chr(10))[0]} zorunlu; ","")')
        TRN = {"t": "Kalınlık", "w": "En", "h": "Yükseklik", "d": "Çap", "wall": "Et", "mesh": "Göz aralığı", "len": "Boy"}
        for k in NUM:
            c = f"{L[k]}{i}"
            checks.append(f'IF({c}="","",IF(OR(NOT(ISNUMBER({c})),{c}<=0),"{TRN[k]}: sıfırdan büyük sayı olmalı; ",IF(ROUND({c},3)<>{c},"{TRN[k]}: en çok 3 ondalık; ","")))')
        T, W, H, D, WA, M = (f"N({L[k]}{i})" for k in ["t", "w", "h", "d", "wall", "mesh"])
        checks += [
            f'IF(AND(OR({kind}="ErwTube",{kind}="RoundTube",{kind}="PaintedErwTube"),2*{WA}>{D}),"2×et çaptan büyük olamaz; ","")',
            f'IF(AND(OR({kind}="ErwProfile",{kind}="PaintedErwProfile"),OR(2*{WA}>{W},2*{WA}>{H})),"2×et kenardan büyük olamaz; ","")',
            f'IF(AND(OR({kind}="EqualAngle",{kind}="UnequalAngle"),{T}>={W}),"Köşebentte kalınlık enden küçük olmalı; ","")',
            f'IF(AND({kind}="UnequalAngle",{T}>={H}),"Farklı kollu köşebentte kalınlık yükseklikten küçük olmalı; ","")',
            f'IF(AND({kind}="FlatBar",{T}>{W}),"Lamada kalınlık en ≤ olmalı; ","")',
            f'IF(AND({kind}="WeldedMesh",{D}>={M}),"Hasırda tel çapı göz aralığından küçük olmalı; ","")',
            *forbidden_checks(kind, i),
            f'IF(AND({L["ser"]}{i}<>"",SUMPRODUCT(--EXACT({L["ser"]}{i},{SERIES_ARR}))=0),"Profil serisi UPN/NPI/IPE/HEA/HEB/HEM olmalı; ","")',
            f'IF({L["size"]}{i}="","",IF(OR(LEN({L["size"]}{i})>{PROFILE_SIZE_MAX},SUMPRODUCT(ISERROR(FIND(MID({L["size"]}{i},{POS_ARR},1),"{SIZE_CHARS}"))*({POS_ARR}<=LEN({L["size"]}{i})))>0),"Profil ölçüsü en çok {PROFILE_SIZE_MAX} karakter; yalnız büyük harf, rakam ve nokta; ",""))',
            f'IF(AND(OR({",".join(f"{kind}=" + chr(34) + k + chr(34) for k in SURFACE_KINDS)}),{L["coatcls"]}{i}<>"",OR(LEN({L["coatcls"]}{i})>{SURFACE_MAX},LEFT({L["coatcls"]}{i},1)=" ",RIGHT({L["coatcls"]}{i},1)=" ")),"Yüzey en çok {SURFACE_MAX} karakter, baş/son boşluksuz; ","")',
            f'IF(AND({kind}="Rebar",OR({L["coat"]}{i}<>"",{L["coatcls"]}{i}<>"")),"İnşaat demirinde kaplama alanı yok, boş kalır (KIM-D69); ","")',
            f'IF(AND({L["grade"]}{i}<>"",COUNTIF(Degerler!$A$2:$A${len(APPROVED_GRADES) + 1},{L["grade"]}{i})=0),"Kalite listede yok; ","")',
            f'IF(COUNTIF(Degerler!$F$2:$F${len(SALES_UNITS) + 1},{L["sales"]}{i})=0,"Satış birimi listede yok; ","")',
            f'IF(AND({L["tut"]}{i}="E",COUNTIFS(${L["tut"]}${first}:${L["tut"]}${last},"E",${L["key"]}${first}:${L["key"]}${last},{L["key"]}{i})>1),"Mükerrer kart (aynı aile/ölçü/kalite/kaplama/boy); ","")',
        ]
        s[f"{L['chk']}{i}"] = f'=IF(AND({L["fam"]}{i}="",{L["name"]}{i}=""),"",IF({L["tut"]}{i}="H","",' + "&".join(checks) + "))"
    for k in ["tut", "grade", "coat", "coatcls", "sales", "kind"]:
        list_dv(s, f"{L[k]}{first}:{L[k]}{last}", LIST[k])
    list_dv(s, f"{L['ser']}{first}:{L['ser']}{last}", '"' + ",".join(PROFILE_SERIES) + '"',
            error="Profil serisi UPN, NPI, IPE, HEA, HEB veya HEM olmalı (NPU = UPN).")
    sz = f"{L['size']}{first}"
    custom_dv(s, f"{L['size']}{first}:{L['size']}{last}",
              f'=AND(LEN({sz})<={PROFILE_SIZE_MAX},EXACT({sz},UPPER({sz})),ISERROR(FIND(" ",{sz})),ISERROR(FIND("-",{sz})),ISERROR(FIND(",",{sz})))',
              f"Profil ölçüsü en çok {PROFILE_SIZE_MAX} karakter; yalnız büyük harf, rakam ve nokta (ör. 200, 100A, 22.5).")
    flag_cf(s, f"{L['chk']}{first}:{L['chk']}{last}", f"{L['chk']}{first}")
    s.conditional_formatting.add(f"A{first}:{L['note']}{last}", FormulaRule(formula=[f'${L["tut"]}{first}="H"'], fill=GREY_FILL))
    s.auto_filter.ref = f"A1:{L['chk']}{last}"

wb._sheets = [wb[n] for n in ["Nasil_Doldurulur", "SAC", "BRP", "HAD", "INS", "HRD", "HZM", "Degerler"]]
wb.active = 1
wb.save(OUT)
print(counts)
