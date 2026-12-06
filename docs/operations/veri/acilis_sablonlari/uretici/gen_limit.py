import sys
from openpyxl import Workbook
from openpyxl.comments import Comment
from common import *
OUT=sys.argv[1]; N=3000; CUR=["TRY","USD","EUR","GBP"]
COLS=[("partyCode",16,True,"Müşterinin Mikro cari kodu (cari açılış dosyasındaki sourceId/integrationCode).","text"),
      ("cariUnvan",36,False,"Bilgi: müşteri unvanı (kontrol için; sisteme yazılmaz).","text"),
      ("calismaSekli",12,True,"Vadeli (açık hesap) veya Pesin (avansla).","enum"),
      ("currencyCode",9,True,"Limitin para birimi; her satırda zorunlu, sistem varsayılan seçmez. Dövizle çalışılan müşteride döviz (YOL-D78).","cur"),
      ("creditLimit",14,True,"Limit tutarı (0 veya pozitif, en çok 2 ondalık). Başlangıçta herkes 0; sık sevk yapılan vadeli müşterilere açılıştan önce limit yazılır (Sinan, 6 Aralık 2026).","dec"),
      ("belirleyen",18,False,"Limiti öneren müdür (rol adı; ör. Satış/Alış Müdürü, Finans Müdürü).","text"),
      ("gerekce",34,False,"Limit gerekçesi / not (0'dan farklı limitlerde önerilir).","text")]
wb=Workbook(); n=wb.active; n.title="Nasil_Doldurulur"
d=wb.create_sheet("Limitler")
for i,(c,w,req,h,t) in enumerate(COLS+[("Kontrol",70,False,"Formül: boş = sorun yok","calc")],start=1):
    x=d.cell(1,i,c); x.font=HEAD; x.fill=HEAD_FILL; x.comment=Comment(("ZORUNLU. " if req else "")+h,"Göymen ERP")
    d.column_dimensions[get_column_letter(i)].width=w
d.freeze_panes="A2"; last=N+1
for r in range(2,last+1):
    for i in range(1,len(COLS)+2):
        d.cell(r,i).font=BASE
    d.cell(r,1).number_format="@"; d.cell(r,8).fill=CALC_FILL
    A,C,D,E=f"A{r}",f"C{r}",f"D{r}",f"E{r}"
    ch=[f'IF({A}="","partyCode zorunlu; ",IF(COUNTIF($A$2:$A${last},{A})>1,"Aynı müşteri birden fazla satırda (müşteri başına tek limit); ",""))',
        f'IF(OR({C}="Vadeli",{C}="Pesin"),"","calismaSekli Vadeli veya Pesin olmalı; ")',
        f'IF({D}="","currencyCode zorunlu (YOL-D78); ",IF(OR({D}="TRY",{D}="USD",{D}="EUR",{D}="GBP"),"","currencyCode TRY/USD/EUR/GBP; "))',
        f'IF({E}="","creditLimit zorunlu (başlangıç 0); ",IF(OR(NOT(ISNUMBER({E})),{E}<0),"creditLimit 0 veya pozitif sayı olmalı; ",IF(ROUND({E},2)<>{E},"creditLimit en çok 2 ondalık; ","")))',
        f'IF(AND({C}="Pesin",ISNUMBER({E}),{E}>0),"Uyarı: peşin müşteride limit 0 yazılması kararlaştırıldı; ","")',
        f'IF(AND(ISNUMBER({E}),{E}>0,G{r}=""),"Uyarı: 0 dışı limitte gerekçe önerilir; ","")']
    d[f"H{r}"]=f'=IF(COUNTA(A{r}:G{r})=0,"",'+"&".join(ch)+")"
list_dv(d,f"C2:C{last}",'"Vadeli,Pesin"'); list_dv(d,f"D2:D{last}",'"TRY,USD,EUR,GBP"')
d.conditional_formatting.add(f"H2:H{last}",FormulaRule(formula=['AND(LEN(H2)>0,ISERROR(SEARCH("Uyarı",H2)))'],fill=RED_FILL))
d.conditional_formatting.add(f"H2:H{last}",FormulaRule(formula=['ISNUMBER(SEARCH("Uyarı",H2))'],fill=ORANGE_FILL))
o=wb.create_sheet("Ornek_SENTETIK")
for i,(c,*_r) in enumerate(COLS,start=1): o.cell(1,i,c).font=HEAD; o.cell(1,i).fill=HEAD_FILL
for i,v in enumerate(["120.01.SNT001","SENTETIK Örnek Ticaret","Vadeli","TRY",0,"","Başlangıç 0"],start=1):
    x=o.cell(2,i,v); x.font=EX; x.fill=EX_FILL
text_sheet(n,"Müşteri Kredi Limiti Açılış Listesi (GDC) — nasıl doldurulur",[
 "Müşteri kredi limitleri açılışta bu listeyle toplu yüklenir; dosyanın tamamını yetkili onaylar, hazırlayan onaylayamaz (YOL-D76, YOL-D51). Sistemde bu dosya türü yeni geliştirilecek (YOL-D76); bu dosya hazırlık listesidir.",
 "GİZLİLİK: Dolu dosya gerçek müşteri ve limit bilgisi içerir; GitHub'a, PR'a veya yoruma konmaz.","",
 "## Sinan kararları (6 Aralık 2026)",
 "• Kapsam: açık hesap (vadeli) çalışılan bütün aktif müşteriler; peşin müşteriler de 0 limitle girer (ödeme önceden alınınca sevk onaysız geçer; eşit değer limit içidir, SAT-D49).",
 "• Mikro'da limit yoktur; limitleri ERP'de yetkililer belirler. Başlangıçta herkes 0 limitle açılır; en sık sevk yapılan vadeli müşterilere (ör. ilk 20–30) açılıştan önce Satış/Finans müdürleri limit yazar ve aynı dosyada onaylanır. Diğerleri ilk sevkte tek seferlik istisna onayıyla geçer ve onay verene limit tanımlama kısayolu çıkar (FNS-D30). Limitler zamanla tanımlanır.",
 "• Hazırlayan: Finans Uzmanı; onaylayan: Finans Müdürü, yoksa Genel Müdür (finance.credit-limits.approve, Critical; tek adım, FNS-D56).","",
 "## Kurallar",
 "• Müşteri başına tek satır; para birimi her satırda zorunlu, sistem varsayılan seçmez (YOL-D78). Limit 0 veya pozitif, en çok 2 ondalık.",
 "• Siparişte limit aşımı uyarıdır; sevkte limit aşımı sevki durdurur, yetkili açıklamalı istisna onayıyla tek sevk için devam eder (FNS-D27). Limit hesabı Satış'ın risk hesaplayıcısıyla yapılır.",
 "• Teminatlar bu dosyada yoktur; açılış hafta sonunda cari kartındaki Finans panelinden tek tek girilir (YOL-D79).",
 "• Kırmızı = hata, turuncu = uyarı."])
wb._sheets=[n,d,o]; wb.active=1; wb.save(OUT); print("ok")
