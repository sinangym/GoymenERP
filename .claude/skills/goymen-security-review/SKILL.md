---
name: goymen-security-review
description: Use when reviewing a Göymen ERP change for security, especially AI-layer, network/egress, authentication, permission, file/document, voice or integration changes - a project-specific threat checklist (company isolation, permission fence, AI-D64 cloud refusal on questions AND tool results, prompt injection via documents and plan-and-show, egress inventory, secrets, on-prem VPN-only exposure) that complements the generic security-review skill and the k3-command-skeleton.
---

# Göymen güvenlik incelemesi

> **Durum:** Kontrol listesi; bulgu sınıflaması (P0/P1) `review-signatures` ile yazılır. Ağ seçenekleri ve test
> matrisi **ÖNERİ — karar değildir**; güvenlik politikası değişikliği Sinan onayı ister.

## Kontrol listesi

**Kimlik ve yetki**
- [ ] Her uç nokta/araç permission'ı sunucuda, taze ölçer; rol adı veya CompanyId sabit kodlanmamış.
- [ ] `CompanyId` sunucudan çözülür; istemciden gelen şirket kimliği yalnız karşılaştırma için.
- [ ] Grant/rol/Critical değişikliği yok (insan kapısı).

**AI katmanı**
- [ ] AI-D64: kişi adı/tutar içeren **soru** ve **araç sonucu** bulut rotasında reddedilir; planlayıcı adımı dahil.
- [ ] Model çıktısı (plan, araç çağrısı) güvenilmez sayılır ve yeniden doğrulanır; komut AI'dan doğrudan çalışmaz.
- [ ] Belge/e-posta serbest metni yalnız şirket içi rotada (AI-D24); prompt injection belgeden gelebilir.
- [ ] "Planla ve göster": AI önerisi kullanıcı onayı olmadan yazma yapmaz; test sentetik veriyle.
- [ ] Gerçek dış çağrı yok; testler no-egress taşıyıcıyla.

**Ağ ve dış bağlantı**
- [ ] ERP dışarıdan erişilebilir yapılmaz (on-prem, yalnız VPN). Yeni dış host = egress envanterine satır + onay.
- [ ] Ses/STT/TTS önerileri yerel; bulut ses sağlayıcısı onaysız açılmaz.

**Sırlar ve veri**
- [ ] Secret, anahtar, `.env`, `.pfx` commit edilmemiş; log'da kişisel veri/tutar yok.
- [ ] Silme yerine pasif/iptal; saklama/imha ayrı politika.
- [ ] Dosya yükleme: tür/boyut sınırı, object storage soyutlaması, şirket sınırı.

**Süreç**
- [ ] `.github/**` değişikliğinde GitHub-hosted runner, secret/deploy yüzeyi yok.
- [ ] Bağımlılık eklendiyse lisans, sürüm, bilinen açık kontrolü ve ayrı onay.
