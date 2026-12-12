"""Bir xlsx sayfasını sistemin okuduğu CSV biçimine yazar.

Kullanım:
    python3 xlsx_to_csv.py <dosya.xlsx> <sayfa> <cikti.csv> [--hazirlik-haric]

- Çıktı: UTF-8 (BOM'suz), virgül ayraçlı, RFC 4180 tırnaklama (yalnız gerektiğinde), satır sonu CRLF.
- Satır 1 başlıktır; başlığı boş olan sağdaki kolonlar yazılmaz.
- Yalnız dolu satırlar yazılır (yazılan kolonların hepsi boşsa satır atlanır).
- Tarihler YYYY-MM-DD; sayılarda ondalık ayıracı noktadır, binlik ayıracı yoktur.
- --hazirlik-haric: hazırlık kolonları (kahverengi başlık) ve "Kontrol" kolonu yazılmaz.
  Stok, finans ve limit dosyalarında kullanılır; cari dosyasının ilk sayfasında bu kolonlar yoktur.
- Formül içeren bir hücre yazılacak kolondaysa dönüştürme durur: CSV'ye formül değil değer girer.
- Bugün yüklenen sayfalarda başlık sözleşmeyle birebir doğrulanır; uymazsa exit 1:
  counterparties (20 kolon), Sayim (stok açılış biçimi v2, 13 kolon), Acik_Alacak ve Acik_Borc (12 kolon),
  Limitler (7 kolon), Cek_Senet (çek/senet şablon v2, 20 kolon).
- Hazırlık sekmeleri (Dis_Depo, Banka_Kasa_Hesaplari) CSV'ye çevrilmez; exit 1.

Türkçe Excel'in "CSV" kaydı ";" ayraçlı olur; sistem bu dosyayı reddeder. Bu araç her zaman virgül kullanır.
"""
import csv
import datetime as dt
import sys
from decimal import Decimal

import openpyxl

PREP_FILL = "7F6000"  # gen_acilis.py: hazırlık kolonu başlık rengi
OPEN_ITEMS = ["sourceSystem", "sourceId", "partyCode", "kalemTuru", "documentNumber", "documentDate", "dueOn", "currencyCode",
              "originalAmount", "outstandingAmount", "faturaKuru", "tlKarsiligi"]
CONTRACTS = {
    "counterparties": ["sourceSystem", "sourceId", "integrationCode", "partyKind", "legalName", "tradeName", "taxId", "taxOffice",
                       "foreignCountryCode", "foreignTaxNumber", "roles", "addressPurpose", "addressLine1", "addressLine2", "district",
                       "city", "postalCode", "countryCode", "phone", "email"],
    "Acik_Alacak": OPEN_ITEMS,
    "Acik_Borc": OPEN_ITEMS,
    "Limitler": ["partyCode", "cariUnvan", "calismaSekli", "currencyCode", "creditLimit", "belirleyen", "gerekce"],
    "Cek_Senet": ["sourceSystem", "sourceId", "direction", "instrumentKind", "status", "serialNumber", "drawer", "bankName",
                  "branchName", "partyCode", "issuedOrReceivedOn", "asOfDate", "dueOn", "currencyCode", "amount", "kur",
                  "tlKarsiligi", "collectionBankAccountCode", "endorseePartyCode", "ownBankAccountCode"],
    "Sayim": ["sourceSystem", "sourceId", "locationCode", "labelCode", "productCode", "mikroStockCode", "heatNumber",
              "coilNumber", "quantityKg", "pieceCount", "weightBasis", "ownerPartyCode", "note"],
}
NOT_CONVERTED = {"Dis_Depo", "Banka_Kasa_Hesaplari"}


def is_prep(cell):
    color = cell.fill.fgColor.rgb if cell.fill is not None and cell.fill.fgColor is not None else None
    return isinstance(color, str) and color.upper().endswith(PREP_FILL)


def text(value):
    if value is None:
        return ""
    if isinstance(value, bool):
        return "true" if value else "false"
    if isinstance(value, dt.datetime):
        if value.time() != dt.time(0, 0):
            raise ValueError(f"saatli tarih desteklenmez: {value}")
        return value.date().isoformat()
    if isinstance(value, dt.date):
        return value.isoformat()
    if isinstance(value, int):
        return str(value)
    if isinstance(value, float):
        if value.is_integer():
            return str(int(value))
        return format(Decimal(repr(value)), "f")
    return str(value)


def convert(path, sheet, out, drop_prep):
    wb = openpyxl.load_workbook(path)
    if sheet not in wb.sheetnames:
        raise SystemExit(f"Sayfa yok: {sheet} (sayfalar: {', '.join(wb.sheetnames)})")
    if sheet in NOT_CONVERTED:
        raise SystemExit(f"{sheet} hazırlık sekmesidir; CSV'ye çevrilmez ve bugün yüklenmez.")
    ws = wb[sheet]
    header = list(ws.iter_rows(min_row=1, max_row=1))[0]
    keep = []
    for cell in header:
        title = cell.value
        if title is None or str(title).strip() == "":
            continue
        if drop_prep and (is_prep(cell) or str(title).startswith("Kontrol")):
            continue
        keep.append(cell.column - 1)
    if not keep:
        raise SystemExit("Başlık satırında yazılacak kolon yok.")
    rows = [[str(header[i].value) for i in keep]]
    expected = CONTRACTS.get(sheet)
    if expected is not None and rows[0] != expected:
        raise SystemExit(f"{sheet}: başlık sözleşmeyle aynı değil ({len(rows[0])} kolon; beklenen {len(expected)}):\n"
                         f"  bulunan:  {','.join(rows[0])}\n  beklenen: {','.join(expected)}")
    for r in ws.iter_rows(min_row=2):
        values = [r[i].value if i < len(r) else None for i in keep]
        for i, v in zip(keep, values):
            if isinstance(v, str) and v.startswith("="):
                raise SystemExit(f"{r[i].coordinate}: formül CSV'ye yazılmaz; değeri yazın veya kolonu çıkarın.")
        cells = [text(v) for v in values]
        if all(c.strip() == "" for c in cells):
            continue
        rows.append(cells)
    with open(out, "w", encoding="utf-8", newline="") as fh:
        writer = csv.writer(fh, delimiter=",", quotechar='"', quoting=csv.QUOTE_MINIMAL, lineterminator="\r\n")
        writer.writerows(rows)
    return len(rows) - 1


if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    flags = {a for a in sys.argv[1:] if a.startswith("--")}
    unknown = flags - {"--hazirlik-haric"}
    if len(args) != 3 or unknown:
        raise SystemExit(__doc__)
    n = convert(args[0], args[1], args[2], "--hazirlik-haric" in flags)
    print(f"{n} veri satırı yazıldı: {args[2]}")
