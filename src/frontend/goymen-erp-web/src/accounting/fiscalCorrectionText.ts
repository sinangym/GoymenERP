export const FISCAL_CORRECTION_TEXT = {
 origin:'Özgün mali kaynak payı (miktar / değer)',originPrior:'Özgün paydan önceki düzeltme (miktar / değer)',
 title:'Kesinleşmiş mali sınıflandırma düzeltmesi', scope:'Kaynak fiş, vergi, cari ve fiziksel stok değiştirilmez. İlgili miktarın kesinleşmiş kaynak değeri, onaylı hesaplar arasında ayrı düzeltme fişine aktarılır.',
 candidates:'Kesinleşmiş kaynaklar', pending:'Onay ve Mikro takip kayıtları', empty:'Bu sayfada kayıt yok.', refresh:'Güncel kayıtları oku', next:'Sonraki sayfa', first:'İlk sayfa', select:'Düzeltme hazırla',
 quantity:'Düzeltilecek gerçek miktar', preview:'Kaynak payını önizle', date:'Düzeltme muhasebe tarihi', reason:'Düzeltme gerekçesi', propose:'Farklı yetkilinin onayına gönder',
 original:'Kesinleşmiş kaynak değeri', selected:'Bu miktarın kaynak değeri', prior:'Önceden düzeltilen miktar / değer', from:'Kaynak hesap', to:'Hedef hesap', unit:'Kaynak birim kimliği', currency:'Para birimi kimliği',
 approve:'Düzeltme fişini onayla', reject:'Talebi reddet', decisionReason:'Karar gerekçesi', own:'Kendi hazırladığınız düzeltmeyi onaylayamazsınız.',
 external:'Mikro düzeltme kanıtı doğrulanana kadar dış mutabakat açıktır. Belge yüklemek mutabakatın tamamlandığı anlamına gelmez.',
 unknown:'İşlem sonucu belirsiz; form kilitli. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı içerikle yeniden sorgulayın. Böylece işlem iki kez kaydedilmez.', retry:'Aynı isteği yeniden gönder', done:'İşlem sahibi tarafından kaydedildi.', refused:'İşlem kabul edilmedi. Güncel kaynağı yeniden okuyun.',
 invalid:'Gerçek miktarı, muhasebe tarihini, açık dönemi ve gerekçeyi tamamlayın.',
 statuses:{Pending:'Farklı yetkili onayı bekliyor',Approved:'Düzeltme fişi kaydedildi',Rejected:'Reddedildi'},
 purposes:{'production-input':'Üretim girdisi',resale:'Ticari mal'},
} as const
