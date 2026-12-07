"""S-7 onay limitleri ve eşik değerleri formu (yalnız boş form). Değerler bu depoya girmez; dolu form güvenli kanaldan iletilir."""
import sys
from openpyxl import Workbook
from common import *

OUT = sys.argv[1]
ROWS = [  # alan, ayar, değer (boş), birim, dayanak, sahibi/ekran, not
    ("Satınalma", "Gider alımında GM onayının başladığı tutar (KDV hariç)", None, "TL", "ALS-D136", "Ayarlar → Satınalma onay rotaları (GM girer)", "Altında bölüm sorumlusu (üretim/depo: Operasyon Müdürü) onaylar."),
    ("Satınalma", "Yatırım / bütçe dışı alımda ikinci yönetici onayının başladığı tutar", None, "TL", "ALS-D136", "Ayarlar → Satınalma onay rotaları", "Yatırım ve bütçe dışı her tutarda GM onaylar; bu tutarın üstünde ayrıca ikinci onaycı (bir sonraki satır)."),
    ("Satınalma", "Yatırım üst limitinde ikinci onaycı", None, "rol", "ALS-D136", "Ayarlar → Satınalma onay rotaları", ""),
    ("Satınalma", "'Mal bekleyen fatura'da mal gelmezse iş düşme süresi", None, "gün", "ALS-D137", "Ayarlar → Satınalma", "Satınalma ve muhasebeye iş düşer."),
    ("Muhasebe", "Muhasebe fişinde GM onayının başladığı tutar", None, "TL", "FNS-D136, FNS-D140", "Ayarlar → Muhasebe (şirket bazında)", "Muhasebe Müdürü kesinleştirir; üstünde GM de onaylar. Mali sınıf virmanı da bu limite tabi."),
    ("Muhasebe", "Satışta KDV tevkifatı karşı hesabı", None, "hesap", "S-3", "S-3 hesap eşleme tablosu", "Belirlenene kadar tevkifatlı satış fişi muhasebe kuyruğuna düşer."),
    ("Finans", "Asgari nakit tamponu (GDC)", None, "TL", "FNS-D135", "Ayarlar → Finans (GM girer)", "13 haftalık nakit planı ilk canlı kullanımdan sonra bayrakla gelir."),
    ("Finans", "Rutin giderde onaysız geçen aralık (varsayılan)", None, "± %", "FNS-D143", "Rutin gider kaydı (kayıtta değiştirilebilir)", "Aralık dışındaki fatura sorumluya onaya düşer."),
    ("Satış", "Satış Müdürünün kendi başına verebileceği en yüksek iskonto (liste fiyatından)", None, "%", "ROL-D19, SAT-D67", "Ayarlar → Satış iskonto limitleri (GM + Sistem Yöneticisi)", "Üstü onay yetkisi olan başka kişiye / GM'ye gider. Taban fiyat altı uyarısı ayrıca çalışır."),
    ("Uyarılar", "Vadesi geçen alacak uyarısı", None, "gün", "YOL-D70", "Ayarlar → Uyarı eşikleri", "Risk aşımı uyarısı limit aşıldığı anda çıkar."),
    ("Uyarılar", "Geciken sipariş / sevk uyarısı", None, "iş günü", "YOL-D70", "Ayarlar → Uyarı eşikleri", ""),
    ("Uyarılar", "Düşük marj uyarısı (brüt marj altı)", None, "%", "YOL-D70", "Ayarlar → Uyarı eşikleri", "Marjı yalnız GM ve Satış Müdürü görür (ROL-D21)."),
    ("Uyarılar", "Bekleyen fatura / stok uyumsuzluğu uyarısı", None, "gün", "YOL-D70", "Ayarlar → Uyarı eşikleri", ""),
    ("Yetki", "Acil erişim varsayılan / en uzun süre", None, "saat", "ROL-D29", "Ayarlar → Yetki", "Mevcut karar (ROL-D29)."),
    ("Kredi", "Açılışta müşteri kredi limiti", None, "—", "YOL-D76", "Kredi limiti açılış listesi", "Kredi limiti açılış dosyasıyla girilir."),
]
wb = Workbook()
n = wb.active
n.title = "Nasil"
s = wb.create_sheet("Esikler")
cols = [("Alan", 12, "calc"), ("Ayar", 58, "calc"), ("Değer", 22, "req"), ("Birim", 9, "calc"), ("Dayanak", 18, "calc"), ("Nerede girilir / kim", 42, "calc"), ("Not", 60, "opt")]
header(s, 1, cols)
style_body(s, 2, 1 + len(ROWS), cols)
for i, r in enumerate(ROWS, start=2):
    for j, v in enumerate(r, start=1):
        if v is None:
            continue
        c = s.cell(i, j, v)
        c.alignment = WRAP
text_sheet(n, "S-7 Onay Limitleri ve Eşik Değerleri (GDC)", [
    "Bu form ERP'de Ayarlar ekranlarına girilecek onay limitlerini ve uyarı eşiklerini toplar (KAPANIS_PLANI S-7). Kodda sabit eşik yoktur; değerler şirket bazında Ayarlar'da tutulur ve sonradan değiştirilebilir (YOL-D70, ALS-D136, FNS-D136).",
    "Değer sütunu boştur. Değerleri sisteme girmek bir insan işlemidir: ilgili yetkili Ayarlar'da girer; dolu form kaynak kayıttır.",
    "Tutarlar KDV hariç TL'dir; 'iş günü' şirket takvimine göre sayılır.",
    "GİZLİLİK: Dolu form şirketin onay politikasını içerir; GitHub'a, PR'a veya yoruma konmaz, yalnız güvenli kanaldan iletilir."])
wb._sheets = [n, s]
wb.active = 1
wb.save(OUT)
print("ok")
