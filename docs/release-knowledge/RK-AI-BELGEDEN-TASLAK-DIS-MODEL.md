---
kimlik: RK-AI-BELGEDEN-TASLAK-DIS-MODEL
baslik: Belgeden taslak: dış model kademesi ve seçmeli sorular
durum: uygulanmadi
yetki: ai.panel.use, ai.document-drafts.prepare
kanit: src/backend/GoymenERP.Api/Ai/DocumentDrafts/AiDocumentExternalReader.cs | ExternalModelAiDocumentReader
---
Belgeden taslakta deterministik okuma eksik kalırsa dış model yalnız açık alanları önerir; kişisel veri gönderimden
önce şirket içinde maskelenir, cari unvanı kodla gider ve eşleştirme şirket içinde yapılır. Önerilen her değer
"doğrulanmadı" görünür. Eksik alanlar için birkaç kısa seçmeli soru gelir; seçilen değer oluşturma formuna yazılır ve
kaydı kullanıcı yapar. Dış model hata verirse taslak normal okumayla gelir. Özellik kapalı olduğu için not pakete girmez.
