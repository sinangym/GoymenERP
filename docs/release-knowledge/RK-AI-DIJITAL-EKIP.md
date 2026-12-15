---
kimlik: RK-AI-DIJITAL-EKIP
baslik: Dijital Ekip: ajan kartları ve açık/kapalı durumu
durum: uygulanmadi
yetki: ai.panel.use
kanit: src/backend/GoymenERP.Api/Ai/Agents/AiAgentAvailabilityV1.cs | AiAgentAvailabilityService
---
Dijital Ekip ekranı ilk dalga ajanlarını (Satış Sipariş Asistanı, Satınalma Asistanı, Onay ve takip koordinatörü,
Sevkiyat ve Tahsilat takipçileri) adı, sorumlu yetkisi, izinli araçları ve açık/kapalı durumuyla listeler. Bir ajan
yalnız "AI açık" ve kendi bayrağı açıkken ve güvenlik testinden geçtiyse çalışır; kapalıyken ekranlar normal formla
sürer. Ajan yalnız taslak, öneri, görev ve bildirim üretir; kaydı kullanıcı yapar, onayı yetkili kişi verir. Bayraklar
kapalı olduğu için not pakete girmez.
