"""SENTETIK test data for all opening files. Every company name starts with SENTETIK; identifiers start with 9
(VKN/TCKN/IBAN account parts) and carry valid check digits so the files pass the system rules."""
import datetime as dt, random, sys, openpyxl

random.seed(20261206)
T = sys.argv[1]  # teslim dir


def vkn(prefix9):
    s = prefix9
    tot = 0
    for i in range(1, 10):
        t = (int(s[i - 1]) + 10 - i) % 10
        tot += 9 if t == 9 else (t * 2 ** (10 - i)) % 9
    return s + str((10 - tot % 10) % 10)


def tckn(prefix9):
    d = [int(c) for c in prefix9]
    d10 = ((d[0] + d[2] + d[4] + d[6] + d[8]) * 7 - (d[1] + d[3] + d[5] + d[7])) % 10
    d11 = (sum(d) + d10) % 10
    return prefix9 + str(d10) + str(d11)


def iban(bank5, acct16):
    bban = bank5 + "0" + acct16
    num = "".join(str(ord(c) - 55) if c.isalpha() else c for c in bban + "TR00")
    chk = 98 - int(num) % 97
    return f"TR{chk:02d}{bban}"


CITIES = [("Osmaniye", "Merkez", "80000"), ("Adana", "Seyhan", "01010"), ("Gaziantep", "Şehitkamil", "27500"),
          ("Kahramanmaraş", "Onikişubat", "46100"), ("Hatay", "İskenderun", "31200"), ("Mersin", "Akdeniz", "33010")]
SECT = ["Demir Çelik", "Yapı Malzemeleri", "İnşaat", "Metal Sanayi", "Profil Ticaret", "Makine", "Çelik Konstrüksiyon", "Hırdavat"]

# ---------------- cariler
cariler = []  # dicts
n = 0
def add_party(role, kind="Company", foreign=False, both_idx=None):
    global n
    n += 1
    city, dist, pc = CITIES[n % len(CITIES)]
    name = f"SENTETIK {SECT[n % len(SECT)]} {'A.Ş.' if n % 3 == 0 else 'Ltd. Şti.'} {n:02d}"
    p = dict(kind=kind, legalName=name, city=city, district=dist, postal=pc, phone=f"+90 000 000 00 {n:02d}",
             email=f"muhasebe{n:02d}@sentetik.invalid")
    if foreign:
        p.update(legalName=f"SENTETIK Steel Trading GmbH {n:02d}", country="DE", foreignNo=f"DE9{n:08d}", city="Hamburg", district="", postal="20095", tax="")
    elif kind == "Person":
        p.update(legalName=f"SENTETIK Kişi {n:02d}", tax=tckn(f"9{n:02d}{random.randint(100000, 999999)}"))
    else:
        p["tax"] = vkn(f"9{n:03d}{random.randint(10000, 99999)}")
    p["taxOffice"] = "" if foreign or kind == "Person" else f"SENTETIK {city} VD"
    p["roles"] = role
    cariler.append(p)
    return p

customers, suppliers = [], []
for i in range(18):
    customers.append(add_party("Customer"))
for i in range(7):
    suppliers.append(add_party("Supplier"))
both = [add_party("Both") for _ in range(3)]
person = add_party("Customer", kind="Person")
customers.append(person)
foreign = add_party("Customer", foreign=True)
customers.append(foreign)
ci, si = 1, 1
rows = []
for p in cariler:
    roles = ["Customer", "Supplier"] if p["roles"] == "Both" else [p["roles"]]
    for r in roles:
        if r == "Customer":
            code = f"120.01.{ci:04d}"; ci += 1
        else:
            code = f"320.01.{si:04d}"; si += 1
        p.setdefault("codes", {})[r] = code
        rows.append(["MIKRO", code, code, p["kind"], p["legalName"], "", p.get("tax", ""), p.get("taxOffice", ""),
                     p.get("country", ""), p.get("foreignNo", ""), r, "billing", f"SENTETIK Sanayi Sitesi {random.randint(1, 30)}. Blok No:{random.randint(1, 99)}",
                     "", p["district"], p["city"], p["postal"], p.get("country", "TR"), p["phone"], p["email"]])
for p in both:
    customers.append(p); suppliers.append(p)

wb = openpyxl.load_workbook(f"{T}/Acilis_cari_GDC_sablon_v1.xlsx")
d = wb["counterparties"]
for i, row in enumerate(rows, start=2):
    for j, v in enumerate(row, start=1):
        if v != "":
            d.cell(i, j, v)
wb.save(f"{T}/SENTETIK_Acilis_cari_GDC.xlsx")

# erroneous small file for checker testing
bad = [
    ["MIKRO", "120.09.0001", "", "Company", "SENTETIK Hatalı VKN Ltd.", "", "9000000010", "", "", "", "Customer", "billing", "Adres", "", "", "", "", "TR", "", ""],
    ["MIKRO", "120.09.0002", "", "Company", "SENTETIK Yer Tutucu Ltd.", "", "1111111111", "", "", "", "Customer", "", "", "", "", "", "", "", "", ""],
    ["MIKRO", "120.09.0002", "", "Company", "SENTETIK Tekrar Kod Ltd.", "", "", "", "", "", "Customer", "", "", "", "", "", "", "", "", ""],
    ["MIKRO", "120.09.0003", "", "Company", "SENTETIK Fason Yönsüz Ltd.", "", vkn("990000001"), "", "", "", "Tolling", "", "", "", "", "", "", "", "", ""],
    ["MIKRO", "120.09.0004", "", "Company", "SENTETIK İki Kimlik GmbH", "", vkn("990000002"), "", "DE", "DE123", "Customer", "", "", "", "", "", "", "", "", ""],
    ["MIKRO", "120.09.0005", "", "Company", "SENTETIK Eksik Adres Ltd.", "", vkn("990000003"), "", "", "", "Customer", "billing", "", "", "", "Adana", "", "", "", "kotu eposta"],
    ["MIKRO", "120.09.0006", "", "Company", "SENTETIK Hizmet Rolü Ltd.", "", vkn("990000004"), "", "", "", "Service", "", "", "", "", "", "", "", "", ""],
    ["MIKRO", "120.09.0007", "", "Firma", "SENTETIK Tür Hatalı Ltd.", "", "", "SENTETIK VD", "TR", "", "Customer", "", "", "", "", "", "", "", "", ""],
]
wb = openpyxl.load_workbook(f"{T}/Acilis_cari_GDC_sablon_v1.xlsx")
d = wb["counterparties"]
for i, row in enumerate(bad, start=2):
    for j, v in enumerate(row, start=1):
        if v != "":
            d.cell(i, j, v)
wb.save(f"{T}/SENTETIK_Acilis_cari_HATALI_test.xlsx")

# ---------------- finans
from decimal import Decimal, ROUND_HALF_UP


def fx(cur, day, outst):
    """SENTETIK fatura kuru ve TL karşılığı (YOL-D103/D105, FNS-D164); rastgele sayı üretmez."""
    if cur == "TRY":
        return None, None
    base = {"USD": Decimal("34.2150"), "EUR": Decimal("37.0480")}[cur]
    rate = base + Decimal(day.toordinal() % 30) / Decimal(100)
    tl = (Decimal(str(outst)) * rate).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP)
    return float(rate), float(tl)

DAY0 = dt.date(2026, 11, 30)
wb = openpyxl.load_workbook(f"{T}/Acilis_finans_GDC_v1.xlsx")
ar, ap, cs = wb["Acik_Alacak"], wb["Acik_Borc"], wb["Cek_Senet"]
r = 2
for k, p in enumerate(customers):
    code = p["codes"]["Customer"]
    cur = "EUR" if p is foreign else ("USD" if k % 7 == 3 else "TRY")
    for j in range(1 + k % 3):
        dd = DAY0 - dt.timedelta(days=random.randint(5, 80))
        orig = round(random.uniform(40000, 640000) if cur == "TRY" else random.uniform(3000, 40000), 2)
        outst = orig if j else round(orig * random.choice([1, 1, 0.6, 0.35]), 2)
        ar.append_row = None
        for col, v in enumerate(["MIKRO", f"AR-{code}-{j + 1}", code, "Fatura", f"SNT{2026}{r:05d}", dd, dd + dt.timedelta(days=random.choice([30, 45, 60, 90])), cur, orig, outst, *fx(cur, dd, outst)], start=1):
            if v is not None: ar.cell(r, col, v)
        r += 1
for p in customers[:2]:
    code = p["codes"]["Customer"]
    for col, v in enumerate(["MIKRO", f"AR-{code}-AV", code, "Avans", f"SNT-AV-{r:04d}", DAY0 - dt.timedelta(days=10), None, "TRY", 148750.0, 148750.0], start=1):
        if v is not None: ar.cell(r, col, v)
    r += 1
ar_next = r
r = 2
for k, p in enumerate(suppliers):
    code = p["codes"]["Supplier"]
    cur = "USD" if k % 4 == 1 else "TRY"
    for j in range(1 + k % 2):
        dd = DAY0 - dt.timedelta(days=random.randint(3, 60))
        orig = round(random.uniform(240000, 2400000) if cur == "TRY" else random.uniform(20000, 180000), 2)
        due = dd + dt.timedelta(days=random.choice([30, 60, 90]))
        outst = round(orig * random.choice([1, 0.5]), 2)
        for col, v in enumerate(["MIKRO", f"AP-{code}-{j + 1}", code, "Fatura", f"TED{r:05d}", dd, due, cur, orig, outst, *fx(cur, dd, outst)], start=1):
            if v is not None: ap.cell(r, col, v)
        r += 1
code = suppliers[0]["codes"]["Supplier"]
for col, v in enumerate(["MIKRO", f"AP-{code}-AV", code, "Avans", f"TED-AV-{r:04d}", DAY0 - dt.timedelta(days=7), None, "TRY", 487300.0, 487300.0], start=1):
    if v is not None: ap.cell(r, col, v)
r = 2
# Cek_Senet, template v2 (P2-f2, 20 columns). Received: portfolio, at the bank, endorsed, a bounced cheque, a USD cheque
# and a protested note; given: our own cheques and a note on a bank account (Banka_Kasa_Hesaplari codes, used as the
# account's short code in the system, YOL-D118). A bounced/protested item's receivable is a KarsiliksizEvrak line in
# Acik_Alacak (YOL-D115): the protested note's customer has paid part of it before the opening (outstanding < original).
# The cheque rows draw from their own generator; the shared sequence advances by the 8 draws the v1 rows used, so the
# stock, limit and other SENTETIK files stay unchanged.
cs_rng = random.Random(1307)
for _ in range(8):
    random.random()
RECEIVED = [("Cheque", "InPortfolio", "TRY"), ("Cheque", "InPortfolio", "TRY"), ("Cheque", "AtBank", "TRY"),
            ("Cheque", "Endorsed", "TRY"), ("Cheque", "Bounced", "TRY"), ("Cheque", "InPortfolio", "USD"),
            ("Note", "InPortfolio", "TRY"), ("Note", "Protested", "TRY")]
for k, (kind, status, cur) in enumerate(RECEIVED):
    p = customers[k]
    amount = round(cs_rng.uniform(48000, 300000) if cur == "TRY" else cs_rng.uniform(4000, 25000), 2)
    rate, tl = fx(cur, DAY0, amount) if cur != "TRY" else (None, None)
    due = DAY0 + dt.timedelta(days=15 * (k + 1)) if status not in ("Bounced", "Protested") else DAY0 - dt.timedelta(days=5 + k)
    cheque = kind == "Cheque"
    row = ["MIKRO", f"CK-R-{k + 1}", "Received", kind, status, f"{9000000 + k * 137}", f"SENTETIK Keşideci {k + 1}",
           "SENTETIK Banka A" if cheque else "", "SENTETIK Osmaniye Şb." if cheque else "", p["codes"]["Customer"],
           DAY0 - dt.timedelta(days=10 + k), DAY0, due, cur, amount, rate, tl,
           "BNK-SNTA-TL-01" if status == "AtBank" else "", suppliers[1]["codes"]["Supplier"] if status == "Endorsed" else "", ""]
    for col, v in enumerate(row, start=1):
        if v not in ("", None): cs.cell(r, col, v)
    r += 1
    if status in ("Bounced", "Protested"):
        code = p["codes"]["Customer"]
        outst = amount if status == "Bounced" else round(amount * 0.6, 2)
        line = ["MIKRO", f"AR-{code}-KE", code, "KarsiliksizEvrak", row[5], row[10], due + dt.timedelta(days=2), cur, amount, outst]  # dueOn = bounce/protest day
        for col, v in enumerate(line, start=1):
            ar.cell(ar_next, col, v)
        ar_next += 1
for k, kind in enumerate(["Cheque", "Cheque", "Note"]):
    p = suppliers[k]
    row = ["MIKRO", f"CK-G-{k + 1}", "Given", kind, "Issued", f"{9100000 + k * 211}", "", "", "", p["codes"]["Supplier"],
           DAY0 - dt.timedelta(days=5 + k), DAY0, DAY0 + dt.timedelta(days=20 * (k + 1)), "TRY",
           round(cs_rng.uniform(200000, 900000), 2), None, None, "", "", "BNK-SNTB-TL-01"]
    for col, v in enumerate(row, start=1):
        if v not in ("", None): cs.cell(r, col, v)
    r += 1
hk, bb, kr = wb["Banka_Kasa_Hesaplari"], wb["Kasa_Banka_Bakiye"], wb["Krediler"]
accts = [("BNK-SNTA-TL-01", "Bank", "SENTETIK Banka A", "SENTETIK Osmaniye Şb.", iban("99001", "7000000000000001"), "TRY"),
         ("BNK-SNTA-USD-01", "Bank", "SENTETIK Banka A", "SENTETIK Osmaniye Şb.", iban("99001", "7000000000000002"), "USD"),
         ("BNK-SNTB-TL-01", "Bank", "SENTETIK Banka B", "SENTETIK Adana Şb.", iban("99002", "7000000000000003"), "TRY"),
         ("BNK-SNTB-EUR-01", "Bank", "SENTETIK Banka B", "SENTETIK Adana Şb.", iban("99002", "7000000000000004"), "EUR"),
         ("KASA-OSM-TL", "Cash", "", "", "", "TRY")]
for i, a in enumerate(accts, start=2):
    for col, v in enumerate(list(a) + ["SENTETIK"], start=1):
        if v != "": hk.cell(i, col, v)
amts = {"TRY": (240000, 3400000), "USD": (5000, 90000), "EUR": (2000, 40000)}
for i, a in enumerate(accts, start=2):
    lo, hi = amts[a[5]] if a[1] == "Bank" else (20000, 80000)
    for col, v in enumerate(["MIKRO", f"BK-{i - 1}", a[1], a[0], a[5], round(random.uniform(lo, hi), 2), DAY0], start=1):
        bb.cell(i, col, v)
for i, (c, cur, amt) in enumerate([("KRD-SNTA-01", "TRY", 12300000.0), ("KRD-SNTB-01", "USD", 340000.0)], start=2):
    for col, v in enumerate(["MIKRO", f"KR-{i - 1}", c, cur, amt, DAY0], start=1):
        kr.cell(i, col, v)
wb.save(f"{T}/SENTETIK_Acilis_finans_GDC.xlsx")

# ---------------- kredi limiti
wb = openpyxl.load_workbook(f"{T}/Acilis_kredi_limiti_GDC_v1.xlsx")
l = wb["Limitler"]
for i, p in enumerate(customers, start=2):
    pes = i % 9 == 0
    lim = 0
    if i <= 7 and not pes:
        lim = float(random.choice([600000, 760000, 1200000, 1800000, 2400000]))
    cur = "EUR" if p is foreign else "TRY"
    if p is foreign:
        lim = 45000.0
    vals = [p["codes"]["Customer"], p["legalName"], "Pesin" if pes else "Vadeli", cur, lim, "Finans Müdürü" if lim else "", "SENTETIK: sık sevk" if lim else "Limit tanımsız (0)"]
    for col, v in enumerate(vals, start=1):
        if v != "": l.cell(i, col, v)
wb.save(f"{T}/SENTETIK_Acilis_kredi_limiti_GDC.xlsx")

# ---------------- stok sayım + maliyet (S-2 kartlarından)
s2 = openpyxl.load_workbook(f"{T}/S-2_urun_karti_hazirlik_GDC_v1.xlsx", read_only=True)
def pick(sheet, names):
    ws = s2[sheet]
    hdr = [c.value for c in next(ws.iter_rows(min_row=1, max_row=1))]
    ni, ki, li, di = hdr.index("Önerilen ürün adı"), [i for i, h in enumerate(hdr) if h and h.startswith("kg/m")][0], [i for i, h in enumerate(hdr) if h and h.startswith("Boy")][0], None
    out = {}
    for row in ws.iter_rows(min_row=3, values_only=True):
        if row[ni] in names:
            out[row[ni]] = (row[ki], row[li])
    return out
CARDS = [  # name, sheet, mikro code (one code per card in this set; v2 rows carry productCode, so KIM-D90 multi-card codes also load), type
    ("SICAK RULO 3x1500 S235JR", "SAC", "153.01.SRL", "coil"), ("SICAK RULO 2x1250 S235JR", "SAC", "153.01.SRL02", "coil"),
    ("SICAK RULO 5x1500 S355J2+N", "SAC", "153.01.SRL355", "coil"), ("SOĞUK RULO 1x1250 DC01", "SAC", "153.02.SGRL", "coil"),
    ("GALVANİZ RULO 0,5x1000 DX51D Z100", "SAC", "153.03.GLV", "coil"), ("SICAK SAC 3x1500x3000 S235JR", "SAC", "153.04.SSAC", "sheet"),
    ("SICAK SAC 10x2000x6000 S275JR", "SAC", "153.04.SSAC10", "sheet"), ("SOĞUK SAC 1x1250x2500 DC01", "SAC", "153.05.SGSAC", "sheet"),
    ("SICAK BANT 2x150 S235JR", "SAC", "151.01.BANT", "coil"), ("KUTU PROFİL 40x40x2 6 M", "BRP", "153.10.KUTU", "long"),
    ("KUTU PROFİL 80x40x2 6 M", "BRP", "153.10.KUTU8040", "long"), ("BORU Ø48,3x2,5 6 M", "BRP", "153.11.BORU", "long"),
    ("BOYALI KUTU PROFİL 30x30x1,5 ANTİPAS 6 M", "BRP", "153.12.BKUTU", "long"), ("HEA 200 12 M S235JR", "HAD", "153.20.HEA", "long"),
    ("IPE 160 12 M S235JR", "HAD", "153.21.IPE", "long"), ("NPU 120 6 M S235JR", "HAD", "153.22.NPU", "long"),
    ("KÖŞEBENT 50x50x5 6 M", "HAD", "153.23.KSB", "long"), ("LAMA 40x5 6 M", "HAD", "153.24.LAMA", "long"),
    ("İNŞAAT DEMİRİ Ø12 12 M B500C", "INS", "153.30.DMR", "long"), ("İNŞAAT DEMİRİ Ø16 12 M B500C", "INS", "153.30.DMR16", "long"),
    ("ÇELİK HASIR Q188 2150x5000 B500A", "INS", "153.31.HSR", "mesh"), ("SAC KIRPINTI HURDASI", "HRD", "157.01.HRD", "scrap"),
]
info = {}
for sh in {c[1] for c in CARDS}:
    info.update(pick(sh, {c[0] for c in CARDS if c[1] == sh}))
missing = [c[0] for c in CARDS if c[0] not in info]
assert not missing, missing
wb = openpyxl.load_workbook(f"{T}/Acilis_stok_sayim_maliyet_GDC_v1.xlsx")
sy, mc, de = wb["Sayim"], wb["Maliyet"], wb["Dis_Depo"]
LOC = ["OSM-H2", "OSM-H4", "OSM-H5", "OSM-H7", "GAZ-DEP"]
ERP = {name: f"URN-SNT-{i:04d}" for i, (name, *_x) in enumerate(CARDS, start=1)}  # SENTETIK ERP ürün kodları
r, lbl, used = 2, 1, set()
for name, sh, mk, typ in CARDS:
    kgm, boy = info[name]
    for j in range(random.randint(1, 3)):
        loc = random.choice(LOC)
        adet, kg, note, basis = None, None, "", "Weighed"
        if typ == "coil":
            kg = round(random.uniform(6000, 21000), 1) if "BANT" not in name else round(random.uniform(800, 3000), 1)
        elif typ == "sheet":
            dims = name.split()[2].split("x"); t, w, ln = float(dims[0].replace(",", ".")), float(dims[1]), float(dims[2])
            adet = random.randint(10, 60) if t < 6 else random.randint(2, 8)
            kg = round(t * w * ln * 7.85e-6 * adet, 1)
        elif typ == "long":
            adet = random.choice([25, 37, 49, 61, 100]) if kgm and kgm < 15 else random.randint(4, 20)
            kg = round(float(kgm) * (boy / 1000) * adet, 3); basis = "Theoretical"; note = f"SENTETIK teorik kg = {kgm} kg/m × {boy / 1000:g} m × {adet} adet"
        elif typ == "mesh":
            adet = random.randint(20, 80); kg = round(32.39 * adet, 2); basis = "Theoretical"; note = f"SENTETIK teorik kg = 32,39 kg/levha × {adet} (TS 4559 aday)"
        else:
            kg = round(random.uniform(500, 4000), 1)
        heat = f"SNT{random.randint(10000, 99999)}" if typ in ("coil", "sheet") else ""
        coil = f"R{random.randint(1000, 9999)}" if typ == "coil" else ""
        vals = ["SAYIM", f"SF-{(r - 2) // 10 + 1:03d}/{(r - 2) % 10 + 1}", loc, f"SAY-{lbl:04d}", ERP[name], mk, heat, coil, kg, adet, basis, "", note, name]
        for col, v in enumerate(vals, start=1):
            if v not in ("", None): sy.cell(r, col, v)
        used.add((loc, mk)); r += 1; lbl += 1
# emanet/fason: Sayim sekmesinde sahip cari koduyla ayrı satır (stok değerine girmez; maliyet satırı yok)
vals = ["SAYIM", "SF-EMN/1", "OSM-H5", f"SAY-{lbl:04d}", ERP["SICAK RULO 2x1250 S235JR"], "153.01.SRL02", "", "R0001", 9500.0, None, "Weighed",
        customers[0]["codes"]["Customer"], "SENTETIK emanet: fason dilme için müşteri malı", "SICAK RULO 2x1250 S235JR"]
for col, v in enumerate(vals, start=1):
    if v not in ("", None): sy.cell(r, col, v)
r += 1; lbl += 1
# dış depo (ekstre): sistem henüz kabul etmez; hazırlık sekmesi Dis_Depo
dr = 2
for loc, name, mk in [("EXT-BASTUG", "SICAK SAC 3x1500x3000 S235JR", "153.04.SSAC"), ("EXT-TOSCELIK", "SICAK RULO 3x1500 S235JR", "153.01.SRL")]:
    vals = [f"SENTETIK EKS-001/{dr - 1}", f"SAY-{lbl:04d}", loc, ERP[name], mk, "", "", round(random.uniform(15000, 40000), 1), None, "Weighed",
            "SENTETIK EKS-001", "SENTETIK: dış depo ekstresi", name]
    for col, v in enumerate(vals, start=1):
        if v not in ("", None): de.cell(dr, col, v)
    used.add((loc, mk)); dr += 1; lbl += 1
cost = {}
for i, (loc, mk) in enumerate(sorted(used), start=2):
    cost.setdefault(mk, round(random.uniform(24, 46), 2))
    for col, v in enumerate(["MIKRO", f"MLY-{i - 1}", loc, mk, cost[mk], "SENTETIK Mikro ortalama maliyet (aynı kod her lokasyonda aynı)"], start=1):
        mc.cell(i, col, v)
wb.save(f"{T}/SENTETIK_Acilis_stok_sayim_maliyet_GDC.xlsx")
print("cari satır", len(rows), "müşteri", len(customers), "tedarikçi", len(suppliers), "etiket", lbl, "maliyet satırı", len(used))
