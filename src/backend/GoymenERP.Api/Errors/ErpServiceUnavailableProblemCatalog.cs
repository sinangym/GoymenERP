using System.Collections.Frozen;

namespace GoymenERP.Api.Errors;

/// <summary>What the user may read of one known 503.</summary>
internal sealed record ErpServiceUnavailableText(string Title, string Detail);

/// <summary>
/// K-117: the only 503 reasons that leave the server. A code passes when it is in this list AND the endpoint publishes it for
/// 503 (<c>ProducesErpServiceUnavailable</c>); its text always comes from here, never from the endpoint or an exception.
/// Everything else stays the platform's generic 503. No text says whether something was recorded: a 503 does not prove it.
/// </summary>
internal static class ErpServiceUnavailableProblemCatalog
{
    private const string Retry = "Daha sonra yeniden deneyin.";
    private const string AskAdministrator = "Sorun sürerse yöneticinize bildirin.";
    private const string CheckSettings = "Ayarlar'daki kaydı kontrol edip yeniden deneyin.";
    private const string CheckRecord = "Kaydı yeniden açıp durumunu kontrol edin.";

    /// <summary>YOL-D259: the opening cut-off guard refused a save because no cut-off is approved yet. It keeps the platform's code.</summary>
    internal static ErpServiceUnavailableText OpeningCutoffNotConfigured { get; } = new(
        "Kesim tarihi henüz onaylanmadı.",
        "Açılış kesim tarihi ikinci kişi tarafından onaylandıktan sonra yeniden deneyin.");

    internal static FrozenDictionary<string, ErpServiceUnavailableText> Texts { get; } =
        new Dictionary<string, ErpServiceUnavailableText>(StringComparer.Ordinal)
        {
            // AI
            ["ai_budget_exhausted"] = new("Aylık yapay zekâ kullanım sınırı doldu.", "Bu ayın kullanım sınırına ulaşıldı veya sınır tanımlı değil. ERP işlemleri etkilenmez."),
            ["ai_disabled"] = new("AI asistan kapalı.", "Bu ortamda AI asistan açık değil. ERP işlemleri etkilenmez."),
            ["ai_document_drafts_disabled"] = new("Belgeden taslak hazırlama kapalı.", "Bu ortamda belgeden taslak hazırlama açık değil. ERP işlemleri etkilenmez."),
            ["ai_feature_disabled"] = new("AI asistan bu şirkette kapalı.", "Bu özellik şirketin yapay zekâ ayarlarında kapalı. ERP işlemleri etkilenmez."),
            ["ai_tool_unavailable"] = new("Kaynak şu anda okunamıyor.", "Kaynak modül isteği tamamlayamadı. Daha sonra yeniden deneyin."),
            // Opening batches
            ["counterparty_opening_batch_permission_unregistered"] = new("Cari açılış partileri bu sunucuda henüz yayımlanmadı.", AskAdministrator),
            ["credit_limit_opening_batch_owner_unavailable"] = new("Kredi limiti açılış partileri şu anda kullanılamıyor.", Retry),
            ["credit_limit_opening_batch_permission_unregistered"] = new("Kredi limiti açılış partileri bu sunucuda henüz yayımlanmadı.", AskAdministrator),
            ["instrument_opening_batch_late_gate_unavailable"] = new("Açılış fişinin durumu okunamadı.", "Bunun geç (ek) parti olup olmadığı bilinmiyor. Daha sonra yeniden deneyin."),
            ["instrument_opening_batch_late_last_day_unavailable"] = new("Geç devir son günü okunamadı.", "Ek parti bu tarih Ayarlar'dan okunmadan onaylanamaz. Daha sonra yeniden deneyin."),
            ["instrument_opening_batch_owner_unavailable"] = new("Çek/senet açılış partileri şu anda kullanılamıyor.", Retry),
            ["instrument_opening_batch_permission_unregistered"] = new("Çek/senet açılış partileri bu sunucuda henüz yayımlanmadı.", AskAdministrator),
            ["open_item_opening_batch_late_gate_unavailable"] = new("Açılış fişinin durumu okunamadı.", "Bunun geç (ek) parti olup olmadığı bilinmiyor. Daha sonra yeniden deneyin."),
            ["open_item_opening_batch_late_last_day_unavailable"] = new("Geç devir son günü okunamadı.", "Ek parti bu tarih Ayarlar'dan okunmadan onaylanamaz. Daha sonra yeniden deneyin."),
            ["open_item_opening_batch_owner_unavailable"] = new("Açık kalem açılış partileri şu anda kullanılamıyor.", Retry),
            ["open_item_opening_batch_permission_unregistered"] = new("Açık kalem açılış partileri bu sunucuda henüz yayımlanmadı.", AskAdministrator),
            ["opening_late_ledger_owner_unavailable"] = new("Geç açılış defter günü için gereken bilgiler okunamadı.", Retry),
            ["opening_late_transfer_unavailable"] = new("Geç devir durumu okunamadı.", Retry),
            ["treasury_opening_batch_owner_unavailable"] = new("Kasa/banka açılış partileri şu anda kullanılamıyor.", Retry),
            ["treasury_opening_batch_permission_unregistered"] = new("Kasa/banka açılış partileri bu sunucuda henüz yayımlanmadı.", AskAdministrator),
            // Counterparty
            ["counterparty_completeness_unavailable"] = new("Cari kartın tamlık bilgisi okunamadı.", Retry),
            // Finance
            ["finance_customer_refund_cash_use_unavailable"] = new("Sevkte kullanılan tutar okunamadı.", Retry),
            ["official_invoice_provider_unavailable"] = new("Resmî fatura bilgisi okunamadı.", Retry),
            // Inventory
            ["inventory_customer_receipt_unavailable"] = new("Müşteri malı kabulü okunamadı.", Retry),
            ["inventory_customer_return_stock_unavailable"] = new("Müşteri iadesinin stok durumu okunamadı.", Retry),
            ["inventory_goods_receipt_quantity_profile_unavailable"] = new("Mal kabulünün miktar profili okunamadı.", CheckSettings),
            ["inventory_goods_receipt_reversal_quantity_profile_unavailable"] = new("Mal kabulü geri alma işleminin miktar profili okunamadı.", CheckSettings),
            ["inventory_goods_receipt_reversal_unavailable"] = new("Mal kabulünün geri alma durumu okunamadı.", Retry),
            ["inventory_goods_receipt_unavailable"] = new("Mal kabulünün stok kaydı okunamadı.", Retry),
            ["inventory_kg_profile_unusable"] = new("Şirketin onaylı kg profili bu tarih için kullanılamıyor.", CheckSettings),
            ["inventory_label_classification_permission_unregistered"] = new("Etiket sınıflandırma bu sunucuda henüz yayımlanmadı.", AskAdministrator),
            ["inventory_label_detail_unavailable"] = new("Etiketin ayrıntısı okunamadı.", Retry),
            ["inventory_label_genealogy_unavailable"] = new("Etiketin kayıtlı durumu okunamadı.", CheckRecord),
            ["inventory_label_trace_unavailable"] = new("Etiketin izleme bilgisi okunamadı.", Retry),
            ["inventory_location_unavailable"] = new("Depo ve konum bilgisi okunamadı.", Retry),
            ["inventory_movement_timeline_unavailable"] = new("Stok hareketleri okunamadı.", Retry),
            ["inventory_negative_stock_attempts_unavailable"] = new("Eksi stok denemeleri okunamadı.", Retry),
            ["inventory_opening_cost_unavailable"] = new("Açılış maliyeti okunamadı.", Retry),
            ["inventory_opening_period_unavailable"] = new("Açılış dönemi okunamadı ya da dönem kaydı girilmemiş.", "Açılış dönemini Ayarlar'da kaydedip yeniden deneyin."),
            ["inventory_owner_account_unavailable"] = new("Mal sahibi cari bilgisi doğrulanamadı.", Retry),
            ["inventory_permission_unregistered"] = new("Bu stok işlemi bu sunucuda henüz yayımlanmadı.", AskAdministrator),
            ["inventory_product_eligibility_unavailable"] = new("Ürünün stokta kullanılabilirliği doğrulanamadı.", Retry),
            ["inventory_shipment_shortfall_unavailable"] = new("Sevk eksiği bilgisi okunamadı.", Retry),
            ["inventory_shortage_warning_unavailable"] = new("Stok eksiği uyarıları okunamadı.", Retry),
            ["inventory_stock_count_unavailable"] = new("Sayımın kayıtlı durumu okunamadı.", CheckRecord),
            ["inventory_stock_scrap_unavailable"] = new("Hurda kaydının durumu okunamadı.", CheckRecord),
            ["inventory_subcontract_allocation_release_unavailable"] = new("Fason ayırma bilgisi okunamadı.", Retry),
            ["inventory_supplier_return_exit_quantity_profile_unavailable"] = new("Tedarikçi iadesinin miktar profili okunamadı.", CheckSettings),
            ["inventory_supplier_return_exit_receipt_trace_invalid"] = new("Tedarikçi iadesinin mal kabulü bağlantısı doğrulanamadı.", AskAdministrator),
            ["inventory_supplier_return_exit_unavailable"] = new("Tedarikçi iadesinin stok çıkışı okunamadı.", Retry),
            ["inventory_waiting_shipment_cost_unavailable"] = new("Maliyet bekleyen sevkler okunamadı.", Retry),
            // Logistics, organization and purchasing
            ["logistics_transfer_departure_unavailable"] = new("Transfer çıkış bilgisi okunamadı.", Retry),
            ["organization_employee_unavailable"] = new("Personel bilgisi okunamadı.", Retry),
            ["organization_fixed_asset_unavailable"] = new("Demirbaş bilgisi okunamadı.", Retry),
            ["organization_location_operator_dependency_unavailable"] = new("Konumun işletmeci bilgisi doğrulanamadı.", Retry),
            ["purchasing_goods_receipt_unavailable"] = new("Satın alma mal kabulü okunamadı.", Retry),
            ["purchasing_joint_closure_material_unknown"] = new("Fasondaki malzemenin durumu okunamadı.", Retry),
            ["purchasing_receipt_adjustment_unavailable"] = new("Mal kabulü düzeltme bilgisi okunamadı.", Retry),
            ["purchasing_supplier_return_invoice_cost_invalid"] = new("Tedarikçi iadesinin fatura maliyeti doğrulanamadı.", AskAdministrator),
            ["purchasing_supplier_return_lineage_unavailable"] = new("Tedarikçi iadesinin kaynak bağlantısı okunamadı.", Retry),
            ["purchasing_supplier_return_unavailable"] = new("Tedarikçi iadesi okunamadı.", Retry),
            // Product
            ["product_cogs_classification_source_unavailable"] = new("Ürün maliyet sınıfı şu anda kullanılamıyor.", Retry),
            ["product_dimension_provider_unavailable"] = new("Ürün ölçüleri okunamadı.", Retry),
            ["product_external_code_source_unavailable"] = new("Ürünün müşteri ve tedarikçi kodları okunamadı.", "Kaydı açıp kontrol edin, gerekirse yeniden deneyin."),
            ["product_item_type_provider_unavailable"] = new("Ürün türü okunamadı.", Retry),
            ["product_package_standard_customer_provider_unavailable"] = new("Müşteri bilgisi doğrulanamadı.", Retry),
            ["product_package_standard_provider_unavailable"] = new("Paket standardı okunamadı.", Retry),
            ["product_paint_membership_source_unavailable"] = new("Boya ürünleri şu anda kullanılamıyor.", Retry),
            ["product_price_list_permission_unregistered"] = new("Fiyat listeleri bu sunucuda henüz yayımlanmadı.", AskAdministrator),
            ["product_price_list_unavailable"] = new("Fiyat listesi okunamadı.", Retry),
            ["product_profile_weight_file_vault_unavailable"] = new("Belge kasası kullanılamıyor.", Retry),
            ["product_profile_weight_provider_unavailable"] = new("Profil ağırlık tablosu okunamadı.", Retry),
            ["product_purpose_profile_source_unavailable"] = new("Ürün kullanım amacı profili okunamadı.", Retry),
            ["product_write_contention"] = new("Aynı ürün kaydında başka bir işlem sürüyordu.", "Kaydı açıp kontrol edin, gerekirse yeniden deneyin."),
            // Reporting
            ["reporting_permission_unregistered"] = new("Bu rapor bu sunucuda henüz yayımlanmadı.", AskAdministrator),
            ["reporting_source_not_connected"] = new("Bu raporun kaynağı henüz bağlı değil.", "Sayı gösterilmez. Yöneticinize bildirin."),
            ["reporting_source_unavailable"] = new("Raporun kaynak modülü şu anda yanıt veremiyor.", Retry),
            ["reporting_time_zone_unavailable"] = new("İş günü saat dilimi okunamadı.", CheckSettings),
            // Sales
            ["sales_customer_return_finance_refusal_unavailable"] = new("Finans'ın iade ret kaydı okunamadı.", Retry),
            ["official_cancellation_evidence_unavailable"] = new("Resmî iptal kanıtı okunamadı.", Retry),
            ["official_cancellation_finance_unavailable"] = new("Resmî iptalin Finans durumu okunamadı.", Retry),
            ["official_cancellation_source_unavailable"] = new("Resmî iptal bilgisi okunamadı.", Retry),
            ["reference_provider_invalid"] = new("Bağlı kayıt bilgisi doğrulanamadı.", Retry),
            ["sales_cash_conversion_terms_unavailable"] = new("Peşine çevirme koşulları okunamadı.", Retry),
            ["sales_cash_conversion_vehicle_state_unavailable"] = new("Siparişin araç durumu okunamadı.", Retry),
            ["sales_customer_return_accepted_quantity_unreadable"] = new("Kabul edilen iade miktarı okunamadı.", Retry),
            ["sales_customer_return_finance_port_unavailable"] = new("Müşteri iadesinin Finans bilgisi okunamadı.", Retry),
            // Settings
            ["settings_access_denied"] = new("Şirket ayarı okunamadı.", AskAdministrator),
            ["settings_decimal_invalid"] = new("Miktar, şirketin ölçü ayarıyla doğrulanamadı.", CheckSettings),
            ["settings_decimal_scale_exceeded"] = new("Miktar, şirketin ölçü ayarındaki ondalık haneye uymuyor.", CheckSettings),
            ["settings_profile_invalid"] = new("Şirketin ölçü ayarı geçersiz.", CheckSettings),
            ["settings_provider_unavailable"] = new("Şirket ayarı şu anda okunamıyor.", Retry),
            ["settings_unit_profile_not_found"] = new("Şirketin onaylı bir ölçü profili yok.", CheckSettings),
        }.ToFrozenDictionary(StringComparer.Ordinal);
}
