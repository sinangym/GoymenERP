---
kimlik: RK-MUHASEBE-TERS-KAYIT-ONAY
baslik: Ters kayıt önerisini açma ve onaylama
durum: yayinda
yetki: accounting.journal.reverse.approve
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.cs | /journal-reversal-proposals/{proposalId:guid}
kanit: src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Application/AccountingJournalReversalServiceV1.ProposalRead.cs | IAccountingJournalReversalProposalReadV1
---
Bir fiş için hazırlanmış ters kayıt önerisi, onay ekranında kendi numarasıyla yeniden açılır. Ekran öneriyi yalnız
seçili şirkette ve ters kayıt onay izniyle gösterir; başka şirketin önerisi "bulunamadı" görünür. Açmak hiçbir kayıt
yazmaz. Öneriyi hazırlayan kişi kendi önerisini onaylayamaz; onay ayrı bir kişi tarafından verilir ve ters fiş o anda
oluşur.
