namespace GoymenERP.BuildingBlocks.Security;

public static class ErpPermissions
{
    /// <summary>KIM-D21/KIM-D56: Critical company-opening registration; group eligibility is explicit and human-owned, no grant.</summary>
    public const string OrganizationCompaniesOpen = "organization.companies.open";

    /// <summary>KIM-D56: explicit group first-Admin selection; registered only, no grant or new Critical classification.</summary>
    public const string IdentityCompanyFirstAdminAssign = "identity.company-setup.first-admin.assign";

    public const string OrganizationContextRead = "organization.context.read";
    public const string OrganizationSitesRead = "organization.sites.read";
    public const string OrganizationLocationsRead = "organization.locations.read";
    public const string OrganizationWorkCentersRead = "organization.work-centers.read";
    public const string OrganizationLocationsStatusUpdate =
        "organization.locations.status.update";

    /// <summary>
    /// Organization master edit (create and edit sites, locations and work centres), the owner's
    /// OrganizationPermissionManifestV1 names. Sites write is company-wide only (a site has no parent inside the
    /// company); locations and work-centres write are scoped like <see cref="OrganizationLocationsStatusUpdate"/>.
    /// None is Critical: no source makes a master-data edit a grant-time dual-control duty. The user's decision of
    /// 2026-09-27 grants them only to a disposable org03 browser actor; the real-user mapping stays a human gate.
    /// </summary>
    public const string OrganizationSitesWrite = "organization.sites.write";
    public const string OrganizationLocationsWrite = "organization.locations.write";
    public const string OrganizationWorkCentersWrite = "organization.work-centers.write";

    /// <summary>
    /// B-15 work-centre calendar master (URT-D11 "hat bazında değiştirilebilir"): PUT
    /// /api/v1/organization/work-centers/{id}/calendar, the owner's OrganizationPermissionManifestV1 name. Scoped like
    /// <see cref="OrganizationWorkCentersWrite"/> (site / location / work-centre). Not Critical. Registered, not granted:
    /// which persona holds it is a human gate.
    /// </summary>
    public const string OrganizationWorkCenterCalendarsWrite = "organization.work-centers.calendar.write";

    /// <summary>
    /// KIM-D28 / DEC-ORG-005 company tax number (VKN): propose the resolved company's VKN or a change of it (the
    /// maker), and approve or reject someone else's proposal (the checker) — the owner's
    /// OrganizationCompanyTaxIdPermissionsV1 names. Registered, not granted: no role, seed or user receives them here (who
    /// holds them is a human gate). Company-wide only: the company record has no narrower scope dimension. Not
    /// Critical: whether the approve grant itself needs grant-time dual control is not decided (human gate). Holding
    /// approve never lets the proposer decide their own request: that is the module's maker-checker rule, not a grant.
    /// </summary>
    public const string OrganizationCompanyTaxIdRequest = "organization.company.tax-id.request";

    /// <inheritdoc cref="OrganizationCompanyTaxIdRequest"/>
    public const string OrganizationCompanyTaxIdApprove = "organization.company.tax-id.approve";

    public const string CounterpartyPartiesRead = "counterparty.parties.read";

    /// <summary>
    /// KLN-D158: take the Cari list out of the system as a file. Asked together with <see cref="CounterpartyPartiesRead"/>; reading the
    /// list never implies it. Registered, not granted: no role, seed or user receives it here. Company-wide only; not Critical.
    /// </summary>
    public const string CounterpartyPartiesExport = "counterparty.parties.export";

    public const string CounterpartyPartiesCreate = "counterparty.parties.create";
    /// <summary>KIM-D63: activates a draft cari (MUHM/GM). Registered only; granted to no role or seed (human gate).</summary>
    public const string CounterpartyPartiesActivate = "counterparty.parties.activate";
    public const string CounterpartyPartiesUpdateBasic = "counterparty.parties.update.basic";
    public const string CounterpartyAccountsCreate = "counterparty.accounts.create";
    public const string CounterpartyAccountsStatusUpdate =
        "counterparty.accounts.status.update";

    /// <summary>
    /// AT-009 (user decision 2026-09-30): enter a Cari's first VKN/TCKN and propose a change of an existing one (the
    /// maker), and approve or reject someone else's proposal (the checker) — the Counterparty owner's names
    /// (CounterpartyTaxIdentityPermissionsV1). Registered, not granted: no role, seed or user receives them here.
    /// Company-wide only, as every Counterparty name. Approve is Critical (a VKN/TCKN change is a critical master
    /// change under CARI-DEC-004, as the bank account is); update is not. Holding approve never lets the proposer
    /// decide their own request: that is the module's maker-checker rule, not a grant.
    /// </summary>
    public const string CounterpartyPartiesTaxIdentityUpdate = "counterparty.parties.tax-identity.update";

    /// <inheritdoc cref="CounterpartyPartiesTaxIdentityUpdate"/>
    public const string CounterpartyPartiesTaxIdentityApprove = "counterparty.parties.tax-identity.approve";

    /// <summary>
    /// SAT-D57 (Sinan, 2026-10-27): manage the company's customer (price) group list (create, rename, deactivate,
    /// reactivate) and assign a group to a Cari card's company account — the Counterparty owner's names
    /// (CounterpartyCustomerGroupPermissionsV1). Registered, not granted: no role, seed or user receives them here.
    /// Company-wide only, as every Counterparty name. Not Critical: no source makes a group list or its assignment a
    /// grant-time dual-control duty.
    /// </summary>
    public const string CounterpartyCustomerGroupsManage = "counterparty.customer-groups.manage";

    /// <inheritdoc cref="CounterpartyCustomerGroupsManage"/>
    public const string CounterpartyAccountsCustomerGroupAssign = "counterparty.accounts.customer-group.assign";

    /// <summary>
    /// AG-046: assign (or clear) the responsible person of a Cari card's company account. Registered, not granted: no
    /// role, seed or user receives it here. Company-wide only; not Critical.
    /// </summary>
    public const string CounterpartyAccountsResponsibleAssign = "counterparty.accounts.responsible.assign";

    /// <summary>
    /// SAT-D102 / SAT-D119 (Sinan, 2026-10-28 and 2026-10-31): record the e-belge (e-Fatura / e-Arşiv) status check and
    /// set or clear the e-Fatura scenario override of the customer's group-level, VKN-shared profile, through the active
    /// company's account for the Cari card — the Counterparty owner's name
    /// (CounterpartyEDocumentPermissionsV1). Registered, not granted: no role, seed or user receives it here (human
    /// gate). Company-wide only, as every Counterparty name. Not Critical: no source makes it a grant-time dual-control
    /// duty. Deliberately not counterparty.parties.update.basic, so existing basic-edit grants are not widened.
    /// </summary>
    public const string CounterpartyAccountsEDocumentUpdate = "counterparty.accounts.e-document.update";

    /// <summary>
    /// ALS-D111 + ALS-D113 (replacing the one-step ALS-D95/ALS-D110 name): propose a change of a Cari card's official
    /// legal name (resmi/hukuki unvan); the name does not change until a different person approves — the Counterparty
    /// owner's name (CounterpartyLegalNamePermissionsV1). Registered, not granted: no role, seed or user receives it here;
    /// the decision names the accounting specialist persona and the grant is a human gate. Company-wide only, as every
    /// Counterparty name. Not Critical. Deliberately not counterparty.parties.update.basic, so existing basic-edit grants
    /// are not widened.
    /// </summary>
    public const string CounterpartiesLegalNamePropose = "counterparties.legal_name.propose";

    /// <summary>
    /// ALS-D111 + ALS-D113: approve or reject a proposed legal-name change (one approval is enough; never the proposer).
    /// Registered, not granted: the decision names the accounting manager or the general manager persona and the grant
    /// is a human gate. Company-wide only. Not Critical.
    /// </summary>
    public const string CounterpartiesLegalNameApprove = "counterparties.legal_name.approve";

    /// <summary>
    /// F-027 / EK-18 #76 (SINAN_KARARLARI_2026-10-21): approve the merge of a duplicate Cari party into a surviving party
    /// at group level — the Counterparty owner's name (CounterpartyPartyMergePermissionsV1). Catalogue registration only:
    /// no role, seed or user receives it here (the group-manager persona grant is a human gate). Company-wide only, and
    /// the merge command measures it in every company that holds an account for either party. Not Critical (#76).
    /// </summary>
    public const string CounterpartyPartiesMergeApprove = "counterparty.parties.merge.approve";

    /// <summary>
    /// KLN-D38 (Sinan, 2026-11-14) rule 2: record that a new legal person succeeds a cari in the active company (the old
    /// company account becomes passive and is linked predecessor → successor). The Counterparty owner's name
    /// (CounterpartyPartySuccessionPermissionsV1). Registered, not granted: no role, seed or user receives it here; who
    /// holds it is a human gate. Company-wide only, as every Counterparty name. Not Critical (no decision makes it so).
    /// It moves no balance: the devir fişi is a separate approved Finance voucher.
    /// </summary>
    public const string CounterpartyPartiesSuccessionRecord = "counterparty.parties.succession.record";

    /// <summary>
    /// ALS-D100 (Sinan, 2026-11-15): deactivate one Cari card's account in every Göymen company in a single group-wide
    /// command — the Counterparty owner's name (CounterpartyGroupDeactivationPermissionsV1). Separate from
    /// counterparty.accounts.status.update, which keeps the per-company deactivation; the decision limits the group
    /// command to the Genel Müdür and Admin personas and keeps it from the Muhasebe Müdürü, so the existing per-company
    /// grants are not widened. Registered, not granted: no role, seed or user receives it here (human gate). Company-wide
    /// only, as every Counterparty name; it is checked in the origin company and again in every target company. Not
    /// Critical: no source makes it a grant-time dual-control duty.
    /// </summary>
    public const string CounterpartyPartiesGroupDeactivate = "counterparty.parties.group-deactivate";

    /// <summary>
    /// FNS-D121 (WP12): read a cari card's IBAN list in the resolved company. IBANs are personal/Confidential data (AI-D42),
    /// so the list has its own read name, separate from counterparty.parties.read. Registered, not granted. Company-wide only.
    /// </summary>
    public const string CounterpartyPartyIbansRead = "counterparty.party-ibans.read";

    /// <summary>
    /// FNS-D121: add an IBAN to a cari card's list and deactivate one (versioned, audited; no deletion). Registered, not
    /// granted. Company-wide only; not Critical.
    /// </summary>
    public const string CounterpartyPartyIbansManage = "counterparty.party-ibans.manage";

    /// <summary>
    /// KIM-D64 / CARI-DEC-004 (AG-034): approve or reject another person's request to add or deactivate a cari IBAN; the
    /// requester can never decide their own. Registered, not granted. Company-wide only; not Critical.
    /// </summary>
    public const string CounterpartyPartyIbansApprove = "counterparty.party-ibans.approve";

    /// <summary>
    /// W5-MIGRASYON/CUTOVER P2-c (YOL-D51, KIM-D60–KIM-D62): approve or reject one submitted Cari opening batch (an
    /// opening-data file of Cari cards) as a whole, bound to its content hash; approval opens, links or maps one Cari per tax
    /// number group in this company, continues an incomplete application and excludes blocked lines with a reason
    /// (YOL-D55/YOL-D61). The Counterparty owner's name (CounterpartyOpeningBatchPermissionsV1). Separate from
    /// <see cref="CounterpartyPartiesCreate"/>, which prepares the file; the service also refuses the submitter's own
    /// decision (hazırlayan ≠ onaylayan). Registration grants nothing: no seeded role or real user receives it, and the role
    /// proposal is left empty for Sinan's decision. Company-wide only, as every Counterparty name. Not Critical: no
    /// approved source adds grant-time dual control.
    /// </summary>
    public const string CounterpartyOpeningBatchesApprove = "counterparty.opening-batches.approve";

    /// <summary>
    /// KIM-D72 (Sinan, 2026-12-03, Issue #1189 7376170493): set, change or clear the accounting program (Mikro) Cari code
    /// (KIM-D60's integration code) on a Cari card's account in the active company, directly and audited, unique in the
    /// company (a code another account holds is refused). The Counterparty owner's name
    /// (CounterpartyIntegrationCodePermissionsV1). Registered, not granted: no role, seed or user receives it here; the
    /// decision names the accounting specialist as the intended holder and the grant is a human gate. Company-wide only,
    /// as every Counterparty name. Not Critical. Deliberately not counterparty.parties.update.basic, so existing basic-edit
    /// grants are not widened. KIM-D92 makes that code the Mikro sales code and adds the Mikro purchase (supplier) code;
    /// KIM-D105 (Sinan, 2026-12-04, Issue #1189 7427393815): the same name edits both codes, still registered, not granted.
    /// </summary>
    public const string CounterpartyAccountsIntegrationCodeUpdate = "counterparty.accounts.integration-code.update";

    /// <summary>
    /// The narrow operational product-selection read (K-1(a), Sinan's decision relayed in Business
    /// #66 5719251344; registration asked for in 5720016574 §3). Registering the name makes it
    /// KNOWN, not granted: no role and no user receives it here, and an actor without an explicit
    /// assignment still gets <see cref="PermissionScope.Denied"/>. It is not the Product master
    /// read and carries no master management, cost/price history, audit or unbounded listing.
    /// Company-wide scope is required: the read answers for the server-resolved company and has no
    /// site, location or work-center dimension, so a narrower assignment would have nothing to mean
    /// (same reason the Counterparty reads are company-wide only).
    /// </summary>
    public const string ProductOperationalSelectionRead = "product.operational-selection.read";

    /// <summary>AT-018 Product-owned, company-scoped price-list read. Registration grants nothing.</summary>
    public const string ProductPriceListsRead = "product.price-lists.read";

    /// <summary>AT-018 Product-owned price-list draft create/revise/version write. Registration grants nothing.</summary>
    public const string ProductPriceListsWrite = "product.price-lists.write";

    /// <summary>AT-018 separate publication authority; write never implies publish. Registration grants nothing.</summary>
    public const string ProductPriceListsPublish = "product.price-lists.publish";

    /// <summary>
    /// SAT-D134 (Sinan, 2026-10-31, <c>SINAN_KARARLARI_2026-10-31_SATIS_EK19.md</c>): the Product owner's ONE name for reading and
    /// setting a product's item type (demir / hurda / hizmet) in the server-resolved company (<c>ProductItemTypePermissionsV1.Manage</c>).
    /// Registered, not granted: no role, seed or user receives it here; who receives it is a human grant gate. Company-wide only.
    /// Not Critical.
    /// </summary>
    public const string ProductItemTypeManage = "product.item-type.manage";

    /// <summary>
    /// BS-9 (Sinan, 2026-11-11, <c>SINAN_KARARLARI_2026-11-11_BEKLEYEN_SORULAR.md</c>): the Product owner's ONE name for reading and
    /// setting the "Ebat/kalınlık" row (section kind and measures, the U-08 conversion input) of a product on the shared card
    /// (<c>ProductDimensionPermissionsV1.Manage</c>). Registered, not granted: no role, seed or user receives it here; who
    /// receives it is a human grant gate. Company-wide only. Not Critical.
    /// </summary>
    public const string ProductDimensionManage = "product.dimension.manage";

    /// <summary>
    /// URN-D15 (STK-S37R): the Product owner's ONE name for reading and importing the company-wide kg/m table of profiles and
    /// round tubes (URN-D13/D16; the file is linked to the import record, every import source-labelled per URN-D14 and audited;
    /// <c>ProductProfileWeightPermissionsV1.Import</c>). Registered, not granted: no role, seed or user receives it here; who
    /// receives it is a human grant gate. Company-wide only. Not Critical.
    /// </summary>
    public const string ProductProfileWeightsImport = "product.profile-weights.import";

    /// <summary>
    /// B-08 / BS-10 (STK-S12): the Product owner's ONE name for reading the company's package standard table, importing it from
    /// an Excel file and editing one product's entry (every version source-recorded and audited;
    /// <c>ProductPackageStandardPermissionsV2.Manage</c>). The consumers' read port measures no permission. Registered, not
    /// granted: no role, seed or user receives it here; who receives it is a human grant gate. Company-wide only. Not Critical.
    /// </summary>
    public const string ProductPackageStandardsManage = "product.package-standards.manage";

    /// <summary>BS-10: explicit paint membership import and maintenance only. Name registration grants no role or actor.</summary>
    public const string ProductPaintMembershipsManage = "product.paint-memberships.manage";

    /// <summary>SAT-D422 global Product card classification name only; company roles never authorize its owner operation.</summary>
    public const string ProductCogsClassificationsManage = "product.cogs-classifications.manage";

    /// <summary>
    /// SAT-D382 (STK-SC36-c): the Product owner's name for approving (from an effective date) or rejecting the package standard
    /// version waiting for approval (<c>ProductPackageStandardPermissionsV3.Approve</c>). Registered, not granted: no role, seed
    /// or user receives it here; who approves is a human grant gate. Company-wide only. Not Critical.
    /// </summary>
    public const string ProductPackageStandardsApprove = "product.package-standards.approve";

    /// <summary>
    /// T07(a) Inventory reads (#310): a label's view and its stock position by position. Registering
    /// the names makes them KNOWN, not granted: no role and no user receives them here; the grant is
    /// a human gate. Company-wide scope is required because the reads are not filtered by site or
    /// location — a site-scoped assignment would otherwise see every location's stock of the company.
    /// Not critical: read-only, no stock, money or identity effect.
    /// </summary>
    public const string InventoryLabelsRead = "inventory.labels.read";

    /// <inheritdoc cref="InventoryLabelsRead"/>
    public const string InventoryBalancesRead = "inventory.balances.read";

    /// <summary>
    /// INV-OPEN-1 part 2: record (and read back) an opening count, the Inventory owner's name
    /// (InventoryPermissionManifestV1.OpeningStockRecord). Sinan's T07 = A (#66 5738113623 §2) decides that
    /// one narrowly authorized user records the opening; the name is the backend owners' technical mapping
    /// (Business #254 5654539215), confirmed by the coordinator. Registered, not granted: no role, seed or
    /// user receives it here. Company-wide only: the count names any location of the company. Not
    /// Critical, as manufacturing.facts.record: a record-type name, and no source makes it a segregated
    /// duty (T07 = A has no maker≠checker). The opening user also needs product.operational-selection.read
    /// for the per-line eligibility (a human grant pairing).
    /// Note: T07=A tekil stok açılışı için değişti; karar dosyası henüz yok.
    /// The single route (POST /api/v1/inventory/opening-counts) is closed by the server setting
    /// Inventory:OpeningCounts:SingleEntryEnabled (default false) until the period check and a second person's approval
    /// are verified on the server; this name, its registration and the file path are unchanged.
    /// </summary>
    public const string InventoryOpeningStockRecord = "inventory.opening-stock.record";

    /// <summary>
    /// STK/T11: create and explicitly release a physical allocation. This Inventory-owned command
    /// permission is deliberately separate from Sales order entry/approval, Logistics writes and the
    /// Inventory read/opening permissions. Registration grants nothing; no seeded role or actor receives
    /// it here. Company-wide only because the allocation command has no narrower scope dimension. It is
    /// not Critical: no approved source adds grant-time dual control for this name.
    /// </summary>
    public const string InventoryPhysicalAllocationWrite = "inventory.physical-allocation.write";

    /// <summary>
    /// STK-S17 / F017-b2 spec §6: read future supply allocations separately from physical stock allocations.
    /// Registered, not granted; company-wide only. No approved source adds Critical grant-time dual control.
    /// </summary>
    public const string InventoryFutureAllocationRead = "inventory.future-allocation.read";

    /// <summary>
    /// STK-S17 / KLN-D26: create or explicitly release a future supply allocation, without a second approval.
    /// Registered, not granted; company-wide only. No role assignment, grant or Critical classification is added.
    /// </summary>
    public const string InventoryFutureAllocationWrite = "inventory.future-allocation.write";

    /// <summary>
    /// R19 / AT-038: record one same-company label split or merge (DEC-LBL-002/003), the Inventory owner's
    /// name (<c>InventoryPermissionManifestV1.LabelTransformationRecord</c>, same string). The literal is the
    /// owner's technical mapping, confirmed by the coordinator (session decision 2026-09-27; technical names are
    /// not Sinan's, #66/5808295853 and #66/5811361336); a separate Inventory-owned command name follows the
    /// STK/T11 separation of #66/5806047097 by analogy only. Registration grants nothing: no seeded role and no
    /// real user receives it; its only grant is a disposable R19 browser test actor in the per-run database, and
    /// the real-user mapping stays with the persona card #66/5802952566. Company-wide only: the command names
    /// labels of the server-resolved company and has no narrower scope dimension. Not Critical: no approved
    /// source adds grant-time dual control for it.
    /// </summary>
    public const string InventoryLabelTransformationRecord = "inventory.label-transformation.record";

    /// <summary>
    /// Classifies one same-company Inventory label as Standard, SecondQuality or Scrap. Registration grants
    /// nothing: no seeded role or real user receives this command. Company-wide only because the label command
    /// has no narrower approved scope dimension. Not Critical: no approved source adds grant-time dual control.
    /// </summary>
    public const string InventoryLabelClassificationWrite = "inventory.label-classification.write";

    /// <summary>
    /// AT-037 / DEC-STK-007 stock count (user decision 2026-09-27): <c>record</c> enters a counted quantity with a
    /// mandatory reason on a label's single position; <c>approve</c> decides a pending difference. Until the
    /// critical-difference threshold is decided (INV-R20-R21-01 Q2, #66/5840984992) every non-zero difference needs
    /// an actor other than its counter (fail-closed maker≠checker). No seeded role or real user receives either name;
    /// the only grants are two different disposable r14 browser test actors, and the real-user mapping stays with the
    /// persona card. Company-wide only, as the label commands. Not Critical: no approved source adds grant-time dual
    /// control for them.
    /// </summary>
    public const string InventoryStockCountRecord = "inventory.stock-count.record";

    /// <inheritdoc cref="InventoryStockCountRecord"/>
    public const string InventoryStockCountApprove = "inventory.stock-count.approve";

    /// <summary>
    /// ST-02 scrap write-off (hurda/fire çıkışı), the stock-count pattern: <c>record</c> enters the scrapped kg of a
    /// label's single position with a mandatory reason; <c>approve</c> decides it and only then posts one Scrap
    /// movement. Until the scrap approval authority is decided every scrap needs an actor other than its recorder
    /// (fail-closed maker≠checker). No seeded role or real user receives either name; the only grants are two
    /// different disposable r14 browser test actors. Company-wide only. Not Critical.
    /// </summary>
    public const string InventoryStockScrapRecord = "inventory.stock-scrap.record";

    /// <inheritdoc cref="InventoryStockScrapRecord"/>
    public const string InventoryStockScrapApprove = "inventory.stock-scrap.approve";

    /// <summary>
    /// B-22a stock transfer (user decisions 2026-10-14 K1/K2/K3/K6): plans a same-company label transfer and
    /// dispatches it only against a final, current Logistics outgoing document. Registration grants nothing: no
    /// seeded role or real user receives this command. Company-wide only because the transfer has no narrower
    /// approved scope dimension. Not Critical: no approved source adds grant-time dual control.
    /// </summary>
    public const string InventoryStockTransferWrite = "inventory.stock-transfer.write";

    /// <summary>
    /// B-22b stock transfer dispatch cancellation (KLN-D20: a separate permission from the transfer write). Reverses a
    /// not-yet-accepted dispatch with a new movement only while the KLN-D25/KLN-D27 window is open and the owner
    /// confirmations are in hand. Registration grants nothing: no seeded role or real user receives this command.
    /// Company-wide only because the transfer has no narrower approved scope dimension. Not Critical: no approved
    /// source adds grant-time dual control.
    /// </summary>
    public const string InventoryStockTransferCancel = "inventory.stock-transfer.cancel";

    /// <summary>
    /// B-22c receipt excess approval (KLN-D24: an overage needs a reason and a maker≠approver approval before it enters
    /// stock). A separate name from <see cref="InventoryStockTransferWrite"/> so the receiver and the approver can be
    /// different people; the service also refuses the receiver's own approval. Registration grants nothing: no seeded
    /// role or real user receives this command. Company-wide only because the transfer has no narrower approved scope
    /// dimension. Not Critical: no approved source adds grant-time dual control. KLN-D92 persona: Stok/Depo Müdürü and
    /// Genel Müdür, a declaration for the grant-time human gate, not a grant: no role, no user, no seed.
    /// </summary>
    public const string InventoryStockTransferOverageApprove = "inventory.stock-transfer.overage-approve";

    /// <summary>
    /// B-22c pending-label loss request (KLN-D23 (c): a pending label may be closed as a loss only with an explanation
    /// and a maker≠approver approval). Records the explanation; it moves no stock. Registration grants nothing: no
    /// seeded role or real user receives this command. Company-wide only because the transfer has no narrower approved
    /// scope dimension. Not Critical: no approved source adds grant-time dual control. KLN-D92 persona: Depo Sorumlusu,
    /// a declaration for the grant-time human gate, not a grant: no role, no user, no seed.
    /// </summary>
    public const string InventoryStockTransferLossRecord = "inventory.stock-transfer.loss-record";

    /// <summary>
    /// B-22c pending-label loss decision (KLN-D23 (c)): approve (write the line off as a transit loss) or reject one
    /// recorded loss request. A separate name from <see cref="InventoryStockTransferLossRecord"/>; the service also
    /// refuses the requester's own decision. Registration grants nothing: no seeded role or real user receives this
    /// command. Company-wide only because the transfer has no narrower approved scope dimension. Not Critical: no
    /// approved source adds grant-time dual control. KLN-D92 persona: Stok/Depo Müdürü and Genel Müdür, a declaration
    /// for the grant-time human gate, not a grant: no role, no user, no seed.
    /// </summary>
    public const string InventoryStockTransferLossApprove = "inventory.stock-transfer.loss-approve";

    /// <summary>
    /// Opening-stock cost submission (SAT-D304 (1), SAT-D372): enter the unit cost of one location's uncosted opening
    /// stock of one product, as a pending submission. It changes no cost ledger until another person approves it.
    /// Registration grants nothing: no seeded role or real user receives this command. Company-wide only because the
    /// cost ledger has no narrower approved scope dimension. Not Critical: no approved source adds grant-time dual
    /// control.
    /// </summary>
    public const string InventoryOpeningCostSubmit = "inventory.opening-cost.submit";

    /// <summary>
    /// Opening-stock cost decision (SAT-D304 (1), SAT-D372): approve (open the average-cost position) or reject one
    /// pending submission. A separate name from <see cref="InventoryOpeningCostSubmit"/>; the service also refuses the
    /// submitter's own decision (giren ≠ onaylayan). Registration grants nothing: no seeded role or real user receives
    /// this command. Company-wide only because the cost ledger has no narrower approved scope dimension. Not Critical:
    /// no approved source adds grant-time dual control.
    /// </summary>
    public const string InventoryOpeningCostApprove = "inventory.opening-cost.approve";

    /// <summary>
    /// W5-MIGRASYON/CUTOVER P2-b (YOL-D51): approve or reject one submitted opening-count batch (an opening-data file of
    /// labelled pieces) as a whole, bound to its content hash; approval records its counts. A separate name from
    /// <see cref="InventoryOpeningStockRecord"/>; the service also refuses the submitter's own decision (hazırlayan ≠
    /// onaylayan). Registration grants nothing: no seeded role or real user receives this command, and the role proposal is
    /// left empty for Sinan's decision. Company-wide only: a batch names any location of the company. Not Critical: no
    /// approved source adds grant-time dual control.
    /// </summary>
    public const string InventoryOpeningStockApprove = "inventory.opening-stock.approve";

    /// <summary>
    /// URT-D38 (AG-042): record the receipt of a customer's own goods brought for processing; the stock stays the customer's
    /// and outside the company's stock value. Registered, not granted: no role, seed or real user receives it here.
    /// Company-wide only: the receipt names any location of the company. Not Critical. The recorder also needs
    /// <c>counterparty.parties.read</c> (the owner check) and <c>product.operational-selection.read</c>, human grant pairings.
    /// </summary>
    public const string InventoryCustomerGoodsReceiptRecord = "inventory.customer-goods-receipt.record";

    /// <summary>
    /// URT-D38 (AG-042): undo one line of a customer goods receipt by a reverse movement. A separate name from
    /// <see cref="InventoryCustomerGoodsReceiptRecord"/> so the grants can differ. Registered, not granted; company-wide only;
    /// not Critical: no approved source makes it a second-person duty.
    /// </summary>
    public const string InventoryCustomerGoodsReceiptReverse = "inventory.customer-goods-receipt.reverse";

    /// <summary>
    /// AI-D45 (SINAN_KARARLARI_2026-11-22_EK_SORULAR.md, WP-A3b): the "maliyet görme izni" for the Inventory moving-average
    /// purchase cost (SAT-D262 <c>IInventoryAverageCostReadPortV1</c>). It governs DISCLOSURE of the stock cost to its holder;
    /// the first reader is the AI assistant's <c>inventory.average-cost.v1</c> READ tool (CONFIDENTIAL, never sent to a cloud
    /// model). Its own name: no other Inventory, Sales or Purchasing name confers it and it confers none (the Sales margin read
    /// stays <see cref="SalesOrdersMarginRead"/>). Registered, not granted: no seeded role and no real user receives it; the
    /// persona → grant mapping is a human gate. Company-wide only, like the other Inventory reads. Not Critical.
    /// </summary>
    public const string InventoryAverageCostRead = "inventory.average-cost.read";

    /// <summary>
    /// Finance bank-account master (FS0, #312): names are the Finance owner's technical mapping
    /// (Business #254 5654539215). Registering them makes them KNOWN, not granted: no role and no
    /// user receives them here, and who holds which is a human gate. All three are company-wide
    /// only: a bank account belongs to the server-resolved company and has no site, location or
    /// work-center dimension. Propose and approve are Critical: the security contract lists the
    /// bank account among critical permissions (docs/security/AI_YETKI_SOZLESMESI.md) and Sinan's
    /// Ö4 (#66 5722637822) makes the approval maker-checker, so their GRANT follows ADR-004 §6
    /// (the requester or target cannot approve their own request). Read is not Critical: it shows
    /// only the label and currency of approved and proposed accounts (a proposal is listed, not
    /// usable, so its approver can see it).
    /// </summary>
    public const string FinanceBankAccountRead = "finance.bank-account.read";
    public const string FinanceBankAccountPropose = "finance.bank-account.propose";
    public const string FinanceBankAccountApprove = "finance.bank-account.approve";

    /// <summary>
    /// Finance cash account (kasa) master (API-30): aligned with the bank-account master's names
    /// (<c>finance.bank-account.*</c>). Registering them makes them KNOWN, not granted: no role and no user
    /// receives them here, and who holds which is a human gate. All three are company-wide only: a cash
    /// account belongs to the server-resolved company and has no site, location or work-center dimension.
    /// Propose and approve are Critical, as the bank master's pair (user decision of 13 November 2026 on
    /// Issue #66); read is not. Approval and rejection are maker-checker in the service and the database
    /// regardless.
    /// </summary>
    public const string FinanceCashAccountRead = "finance.cash-account.read";
    public const string FinanceCashAccountPropose = "finance.cash-account.propose";
    public const string FinanceCashAccountApprove = "finance.cash-account.approve";

    /// <summary>
    /// Passivation and reactivation of a cash account (user decision of 13 November 2026 on Issue #66,
    /// comment 6857269313): the same two-person flow as opening one. Each has its own propose/approve pair so
    /// that who may passivate and who may reactivate stay separate grants (ASSUMPTION-API30-4); a rejection is
    /// the other answer of the approve authority. Critical by that decision; company-wide only; granted to no
    /// role and no user here (grant is a human gate).
    /// </summary>
    public const string FinanceCashAccountPassivationPropose = "finance.cash-account.passivation.propose";
    public const string FinanceCashAccountPassivationApprove = "finance.cash-account.passivation.approve";
    public const string FinanceCashAccountReactivationPropose = "finance.cash-account.reactivation.propose";
    public const string FinanceCashAccountReactivationApprove = "finance.cash-account.reactivation.approve";

    /// <summary>
    /// Finance party credit limit master (API-85a; F018 plan §L1; FNS-D27/D27a, FNS-D56/D57(3)): read; propose
    /// (FNS-D27a, a proposal awaiting another person's decision); approve (FNS-D27/D56, sets, changes or removes a
    /// limit in one audited step, and approves or rejects a proposal; no threshold and no second approval).
    /// Registering them makes them KNOWN, not granted: no role and no user receives them here, and who holds which
    /// is a human gate. Company-wide only: a limit belongs to a company account of the server-resolved company.
    /// Only approve is Critical (FNS-D46, the user's classification); read and propose are not. A proposer never
    /// decides their own proposal, in the service and the database regardless.
    /// </summary>
    public const string FinanceCreditLimitsRead = "finance.credit-limits.read";
    public const string FinanceCreditLimitsPropose = "finance.credit-limits.propose";
    public const string FinanceCreditLimitsApprove = "finance.credit-limits.approve";

    /// <summary>
    /// Finance customer collateral (API-85b; F018 plan §L2; FNS-D57, FNS-D31, FNS-D58): read (a party's collaterals,
    /// their history and the documented-instrument risk) and record (records, changes or releases a customer
    /// collateral in one audited step, effective immediately; no proposer/approver and no threshold, FNS-D57).
    /// Registering them makes them KNOWN, not granted: no role and no user receives them here, and who holds which
    /// is a human gate (persona list FNS-D68). Company-wide only: a collateral belongs to a company account of the
    /// server-resolved company. Not Critical.
    /// </summary>
    public const string FinanceCollateralsRead = "finance.collaterals.read";
    public const string FinanceCollateralsRecord = "finance.collaterals.record";

    /// <summary>
    /// Finance opening balances (FIN-S9; FNS-D23): read (the cash, bank and party opening balances and the Settings
    /// opening period state), propose (a Finance specialist enters an opening balance while the Settings opening period
    /// is open) and approve (a Finance manager approves or rejects it; never its proposer, maker≠approver). Registering
    /// them makes them KNOWN, not granted: no role and no user receives them here; who is the specialist or the manager
    /// (persona → grant) is a human gate (FNS-D23 limits). Company-wide only. Not Critical.
    /// </summary>
    public const string FinanceOpeningBalancesRead = "finance.opening-balances.read";
    public const string FinanceOpeningBalancesPropose = "finance.opening-balances.propose";
    public const string FinanceOpeningBalancesApprove = "finance.opening-balances.approve";

    /// <summary>
    /// Finance credit accounts (FIN-SC47; FNS-D87, FNS-D88, FNS-D93, FNS-D94): read (the company's credit accounts and
    /// their imported bank repayment plans), propose (enters a credit account of one of the four groups with the bank's
    /// plan as given; a plan whose totals do not hold is refused) and approve (approves or rejects it; never its proposer,
    /// maker≠checker). Registering them makes them KNOWN, not granted: no role and no user receives them here, and who
    /// holds which is a human gate. Company-wide only: a credit account belongs to the server-resolved company.
    /// FNS-D109 makes approve Critical; propose and read remain non-Critical. No grant or role is assigned here.
    /// Unrelated to the party credit limit names
    /// (finance.credit-limits.*).
    /// </summary>
    public const string FinanceCreditsRead = "finance.credits.read";
    public const string FinanceCreditsPropose = "finance.credits.propose";
    public const string FinanceCreditsApprove = "finance.credits.approve";

    /// <summary>
    /// Finance official-invoice import commands. Registration makes the Finance owner's exact names
    /// measurable and grants nothing. Both are company-wide because the batch belongs to the
    /// server-resolved company and has no narrower scope dimension. They are not Critical; the
    /// owner service enforces uploader/approver separation at command time.
    /// </summary>
    public const string FinanceOfficialInvoiceImportUpload = "finance.official-invoice-import.upload";

    /// <inheritdoc cref="FinanceOfficialInvoiceImportUpload"/>
    public const string FinanceOfficialInvoiceImportApprove = "finance.official-invoice-import.approve";

    /// <summary>
    /// F-005 D1 (FNS-D17…FNS-D21): the manual official sales invoice record. Registered, not granted (FNS-D26: the
    /// Finance and Accounting roles may later receive both; no role or seed receives either here, the grant is a
    /// human gate). Both are company-wide because the record belongs to the server-resolved company
    /// and has no narrower scope dimension. They are not Critical; the owner service and a database check enforce
    /// recorder/approver separation per person (FNS-D26).
    /// </summary>
    public const string FinanceOfficialSalesInvoicesRecord = "finance.official-sales-invoices.record";

    /// <summary>
    /// F-005 D1 (FNS-D17…FNS-D21) and FNS-D39: approve a pending official sales invoice record, or reject it with a
    /// written reason. Registered, not granted (same human gate as Record). Company-wide only. Not Critical; the owner
    /// service and a database check keep the approver or rejecter different from the recorder (FNS-D26).
    /// </summary>
    public const string FinanceOfficialSalesInvoicesApprove = "finance.official-sales-invoices.approve";

    /// <summary>
    /// FNS-D39: the recorder withdraws their own pending official sales invoice record (nothing is deleted; its
    /// number, ETTN and PDF become free). Registered, not granted: no role, seed or user receives it here; the grant
    /// is a human gate. Company-wide only, like Record and Approve. Not Critical; "only the recorder" is a per-person
    /// rule of the owner service and a database check, not of this catalogue.
    /// </summary>
    public const string FinanceOfficialSalesInvoicesWithdraw = "finance.official-sales-invoices.withdraw";

    /// <summary>
    /// Manufacturing API (MFG-API, #313): the owner's technical mapping of its routes (Business
    /// #254 5654539215), accepted by the coordinator (K-1). Registering the names makes them KNOWN,
    /// not granted: no role and no user receives them here; the grant is a human gate (K-3).
    /// Company-wide scope is required (K-1): the routes do not filter by work center, so a
    /// work-center-scoped assignment would otherwise reach every work center of the company. Not
    /// Critical: no source makes plan creation and approval a segregated duty (K-2).
    /// </summary>
    public const string ManufacturingPlansWrite = "manufacturing.plans.write";

    /// <inheritdoc cref="ManufacturingPlansWrite"/>
    public const string ManufacturingPlansApprove = "manufacturing.plans.approve";

    /// <inheritdoc cref="ManufacturingPlansWrite"/>
    public const string ManufacturingOrdersCreate = "manufacturing.orders.create";

    /// <inheritdoc cref="ManufacturingPlansWrite"/>
    public const string ManufacturingFactsRecord = "manufacturing.facts.record";

    /// <inheritdoc cref="ManufacturingPlansWrite"/>
    public const string ManufacturingOrdersRead = "manufacturing.orders.read";

    /// <summary>
    /// F-009 D3 (API-25, URT-S2): correcting a recorded output declaration — an append-only output reversal plus
    /// Inventory's <c>manufacturing.output-reversal</c> movement. Its own name because recording a fact is not
    /// correcting one (URETIM_EMRI_DUZELTME_ANALIZ D3 names it). Registered, not granted: no role and no user receives
    /// it here; who may correct is a human gate. Company-wide only (the route filters by no work center, so a narrow
    /// grant would fail open). Not Critical: whether a correction is a segregated duty is the same human gate.
    /// </summary>
    public const string ManufacturingFactsCorrect = "manufacturing.facts.correct";

    /// <summary>
    /// The order's close (MFG-ORD, #66 5743488059): its own name, because recording a fact is not
    /// closing an order — a holder of <see cref="ManufacturingFactsRecord"/> does not thereby end the
    /// order's WIP. Registered, not granted, and company-wide only for the reason above (K-1). Not
    /// Critical: no source names the close a segregated duty (K-2); if one does, the flag is a human
    /// decision, not this file's.
    /// </summary>
    public const string ManufacturingOrdersClose = "manufacturing.orders.close";

    /// <summary>
    /// Approves a reasoned Manufacturing close whose persisted Settings snapshot proves the fire ratio is
    /// outside tolerance. Registered company-wide but deliberately not granted by any production role.
    /// It never replaces the normal close permission.
    /// </summary>
    public const string ManufacturingOrdersCloseExceptionApprove =
        "manufacturing.orders.close-exception.approve";

    /// <summary>
    /// URT-D66 (5): editing an open production order — first the order's own termin (URT-D66 (3)), which the decision puts
    /// under "the order edit permission" rather than a termin permission of its own. No order edit name existed before, so
    /// this registers it. Its own name because editing an order is neither creating one, recording a fact nor closing it.
    /// Registered, not granted: no role and no user receives it here; who edits an order is a human gate. Company-wide
    /// only (K-1: the route filters by no work center). Not Critical. URT-D71 declares its holders: the same personas
    /// that edit the plan (<see cref="ManufacturingPlansWrite"/>), company-wide. That is a declaration for the grant-time
    /// human gate, not a grant: this file still gives the name to no role and no user.
    /// </summary>
    public const string ManufacturingOrdersWrite = "manufacturing.orders.write";

    /// <summary>
    /// F-009 D5 (URT-D33/D34): cancelling an open production order that left no net effect (every output reversed, every
    /// issued kilogram returned, no WIP), with a reason; the order is kept as Cancelled, never deleted, and its plan is
    /// released for re-approval. Its own name because cancelling an order is neither creating, editing nor closing one.
    /// Registered, not granted: no role and no user receives it here; who cancels an order is a human gate. Company-wide
    /// only (K-1: the route filters by no work center). Not Critical: no source names the cancel a segregated duty; if one
    /// does, the flag is a human decision.
    /// </summary>
    public const string ManufacturingOrdersCancel = "manufacturing.orders.cancel";

    /// <summary>URT-D32/D77/D85: reasoned reopening under the existing period and Inventory cost fences. Registration only; no role or user grant.</summary>
    public const string ManufacturingOrdersReopen = "manufacturing.orders.reopen";

    /// <summary>
    /// Üretim U2-a (API-11, plan v1 §5.2): cancelling a production plan — a Draft, or an approved plan that opened no
    /// order — with a reason; the plan is kept, never deleted. Its own name because cancelling a plan is neither writing
    /// nor approving one. Registered, not granted: no role and no user receives it here; the grant is a human gate.
    /// Company-wide only for the reason above (K-1: the route filters by no work center). Not Critical.
    /// </summary>
    public const string ManufacturingPlansCancel = "manufacturing.plans.cancel";

    /// <summary>
    /// URT-D106 supersedes URT-D101: moving a plan in the production queue has its own permission.
    /// Registered, not granted; company-wide only. Critical classification and role assignments remain human gates.
    /// </summary>
    public const string ManufacturingPlansReorder = "manufacturing.plans.reorder";

    /// <summary>
    /// URT-S13 (SAT-D316 (3)-(4), URT-D47, URT-D65): reading the company's monthly scrap prices (TL per kg). Its own name
    /// because a price list is neither a plan nor an order. Registered, not granted: no role and no user receives it here;
    /// who sees the price (URT-D57 (1) "like Sales") is a human gate. Company-wide only for the reason above (the route
    /// filters by no work center or site, so a narrow grant would fail open). Not Critical.
    /// </summary>
    public const string ManufacturingScrapPricesRead = "manufacturing.scrap-prices.read";

    /// <summary>
    /// URT-S13 (URT-D47, URT-D65): recording the company's scrap price of one month by hand. Its own name because entering
    /// a price is not recording a production fact. Registered, not granted: who enters the price and under which approval
    /// is not decided (URT-D57 (3) is an author reading), so no role and no user receives it here; the grant is a human
    /// gate. Company-wide only (one effective price per company and month). Not Critical: whether it joins the grant-time
    /// dual-control set is the same human gate. URT-D72: correcting a month's price with a new version and a reason is
    /// under this same name.
    /// </summary>
    public const string ManufacturingScrapPricesWrite = "manufacturing.scrap-prices.write";

    /// <summary>
    /// URT-S19 (B-27, DEC-PRDCT-009, API-42): reading an order's cost trace — its lots, line, fire, subcontract owner,
    /// sales-order link and fact moments, and the production cost port's answer. Its own name because the trace carries
    /// cost data the order read does not (URETIM_HAZIRLIK_PLANI API-42 names it). Registered, not granted: no role and no
    /// user receives it here. Company-wide only (the route filters by no work center or site, so a narrow grant would fail
    /// open). Not Critical. URT-D90 (SINAN-CEVAP 34.16) declares its holders: the Üretim Müdürü, Üretim Planlama and
    /// Genel Müdür personas, company-wide. That is a declaration for the grant-time human gate, not a grant: this file
    /// still gives the name to no role and no user, and no seed carries it.
    /// </summary>
    public const string ManufacturingReportsRead = "manufacturing.reports.read";

    /// <summary>
    /// K4.4 (ORG): reading one production plan back. Its own name because approving a plan is not
    /// reading one, and because until now a plan could be created and approved but **never read
    /// again** — there was no plan read at any layer above the store. Registered, not granted.
    /// <para>
    /// COMPANY-WIDE ONLY, and the reason is the OPPOSITE of the Sales price-read's — written out
    /// because the reason is what the next module inherits, not the membership. Manufacturing
    /// narrows no read by scope: <c>ManufacturingEndpoints</c> contains ZERO occurrences of
    /// <c>IsCompanyWide</c> (measured), and the module's only two scope checks are command fences.
    /// So a site-scoped grant of this name would pass policy and then return EVERY plan of the
    /// company — it would fail OPEN. Membership is what stops that:
    /// <c>ErpAuthorizationService</c> denies a non-company-wide grant of any name in
    /// <see cref="CompanyWideOnly"/>. Contrast <see cref="SalesOrdersPriceRead"/>, which is in the
    /// same set for the reverse hazard: there the module DOES require company-wide, so a narrow
    /// grant would be accepted and then disclose nothing — a dead grant, failing closed. Same
    /// membership, opposite failure; "consistent with the others" would have been the wrong reason.
    /// </para>
    /// <para>
    /// Not Critical: Critical is the grant-time dual-control set, no source makes SEEING a plan a
    /// segregated duty, and <see cref="ManufacturingPlansApprove"/> — the heavier act — is not
    /// Critical either.
    /// </para>
    /// </summary>
    public const string ManufacturingPlansRead = "manufacturing.plans.read";

    /// <summary>
    /// Finance manual-receipt draft (FIN-T04b, #320): the Finance owner's technical names
    /// (FinancePermissionNames, Business #254 5654539215), same strings. Registered, not granted:
    /// no role and no user receives them here; who holds which is a human gate. All three are
    /// company-wide only: drafts, sources and amounts belong to the server-resolved company and the
    /// routes filter by nothing narrower. None is Critical: a draft moves no money and grants no
    /// authority. Record, which does move money, now has its own name below (FIN-T05); Reverse still
    /// has none (FIN-T06, its authority still OPEN-009 — a human decision).
    /// </summary>
    public const string FinanceManualReceiptDraftSave = "finance.manual-receipt.draft.save";

    /// <inheritdoc cref="FinanceManualReceiptDraftSave"/>
    public const string FinanceManualReceiptDraftRead = "finance.manual-receipt.draft.read";

    /// <inheritdoc cref="FinanceManualReceiptDraftSave"/>
    public const string FinanceManualReceiptAmountRead = "finance.manual-receipt.amount.read";

    /// <summary>
    /// FIN-T05: making a manual bank receipt definitive — the Finance owner's name
    /// (<c>FinancePermissionNames.Record</c>, same string), registered here so the port can measure it.
    /// <para>
    /// FIRST, BECAUSE IT IS READ WRONG OTHERWISE: <see cref="Critical"/> governs GRANT-TIME dual control
    /// (ADR-004 §6: the requester or the target may not approve their own grant), not command-time
    /// behaviour. It does not add an approval step to the command, and it is not a "this is dangerous"
    /// marker. Record creates a money event, which makes the classification worth arguing — but the
    /// question it answers is "must two people agree to GRANT this?", and no source decides that: no
    /// maker≠checker, no threshold, no second person is named anywhere for recording a receipt. So it is
    /// NOT Critical, for the same reason as the rest, and the lever is written down rather than pulled:
    /// if Sinan wants a record grant to need two people, Critical is where that decision lands.
    /// </para>
    /// <para>
    /// Company-wide only, argued from what the permission MEANS: a record writes a money event against
    /// the company's own treasury account and its own books; the command carries a company and a source
    /// and has no site, location or work-center dimension at all, so a narrower assignment would have
    /// nothing to be narrower ABOUT. (The port also refuses a non-company-wide scope — corroboration,
    /// not the reason: an implementation detail must not decide an authority classification, or the day
    /// the port changes the classification has nothing left holding it up.)
    /// </para>
    /// Registered, not granted: no seeded role and no user receives it, and who may record is a human
    /// gate. Registration is NOT behaviour-neutral here, unlike a name an endpoint already required: it
    /// moves Record from the port's "name unknown → Unavailable" branch, which asks the authority
    /// nothing, to "name known → measured", which asks and today answers Denied. Both refuse; the honest
    /// one is the second, because the capability now exists and the actor simply does not hold it.
    /// </summary>
    public const string FinanceManualReceiptRecord = "finance.manual-receipt.record";
    public const string FinanceManualReceiptReversePropose = "finance.manual-receipt.reverse.propose";
    public const string FinanceManualReceiptReverseApprove = "finance.manual-receipt.reverse.approve";

    /// <summary>
    /// E-35 / FNS-D210: the approval AFTER a receipt is recorded (FNS-D207: a cash receipt is recorded first and another
    /// person then approves it or rejects it, the rejection writing its own reversal, FNS-D211). One name shared by bank
    /// and cash receipts; the bank receipt flow is unchanged by it. Registered, not granted: no seeded role and no user
    /// receives it, and the grant is a human gate. Company-wide only. Not Critical.
    /// </summary>
    public const string FinanceManualReceiptApprove = "finance.manual-receipt.approve";

    /// <summary>
    /// R47 manual outgoing bank payments. Registration makes these names measurable; it grants
    /// nothing. The records are company-wide and the service revalidates each action afresh.
    /// </summary>
    public const string FinanceManualBankPaymentDraftSave = "finance.manual-bank-payment.draft.save";
    public const string FinanceManualBankPaymentDraftRead = "finance.manual-bank-payment.draft.read";
    public const string FinanceManualBankPaymentApprove = "finance.manual-bank-payment.approve";
    public const string FinanceManualBankPaymentRecord = "finance.manual-bank-payment.record";

    /// <summary>
    /// API-23 maker-checker reversal of a recorded manual outgoing bank payment. Registration makes the names
    /// measurable; it grants nothing (grants stay a human gate). Company-wide only; the approver must differ from
    /// the proposer, enforced by the service and the database.
    /// </summary>
    public const string FinanceManualBankPaymentReversePropose = "finance.manual-bank-payment.reverse.propose";
    public const string FinanceManualBankPaymentReverseApprove = "finance.manual-bank-payment.reverse.approve";

    /// <summary>
    /// FNS-D25 (API-25): the payment not tied to a party — one expense item kept by identity and a mandatory
    /// description. Company-wide, not Critical; registration grants nothing (grants are a human gate).
    /// </summary>
    public const string FinanceExpensePaymentDraftSave = "finance.expense-payment.draft.save";
    public const string FinanceExpensePaymentDraftRead = "finance.expense-payment.draft.read";
    public const string FinanceExpensePaymentApprove = "finance.expense-payment.approve";
    public const string FinanceExpensePaymentRecord = "finance.expense-payment.record";

    /// <summary>
    /// FNS-D24 (API-32/34): the transfer between two treasury accounts of the company — a same-currency virman or a
    /// currency exchange, each one record. Company-wide, not Critical; registration grants nothing (grants are a human
    /// gate).
    /// </summary>
    public const string FinanceCashTransfersRead = "finance.cash-transfers.read";
    public const string FinanceCashTransfersCommit = "finance.cash-transfers.commit";

    /// <summary>
    /// FNS-D208 / FNS-D210, FNS-D221: the approval AFTER a virman (same currency or currency
    /// exchange) is recorded. The virman is recorded first and changes the balances at once; another person (never the recorder) then approves it or rejects it,
    /// the rejection writing its own reversal on the rejection day (FNS-D213/D215). Registered, not granted: no seeded role
    /// and no user receives it, and the grant is a human gate (NEEDS-SINAN on the grant card). Company-wide only. Not Critical.
    /// </summary>
    public const string FinanceCashTransfersApprove = "finance.cash-transfers.approve";

    /// <summary>
    /// AI-D43 (WP-A3c): the treasury (kasa/banka) account balance read from the internal Finance ledger, with the latest
    /// bank statement comparison. Company-wide, not Critical; registration grants nothing (grants are a human gate).
    /// </summary>
    public const string FinanceTreasuryBalanceRead = "finance.treasury-balance.read";

    /// <summary>
    /// DEC-FIN-016 customer cheque / promissory-note portfolio: the Finance owner's names
    /// (FinancePermissionNames, same strings). Registration makes them measurable; it grants nothing — the
    /// user's decision of 2026-09-27 gives them only to the disposable fin01 browser actor, and the real-user
    /// mapping stays a human gate. Company-wide only: the portfolio belongs to the server-resolved company and
    /// has no narrower scope dimension. Not Critical: no source makes receiving, a status change or the
    /// collection a grant-time dual-control duty. The customer is credited at collection (user decision
    /// 2026-09-27); the risk view reads under the read name and discloses amounts only with the amount name.
    /// </summary>
    public const string FinanceCustomerInstrumentRead = "finance.customer-instrument.read";
    public const string FinanceCustomerInstrumentAmountRead = "finance.customer-instrument.amount.read";
    public const string FinanceCustomerInstrumentReceive = "finance.customer-instrument.receive";
    public const string FinanceCustomerInstrumentStatusChange = "finance.customer-instrument.status.change";
    public const string FinanceCustomerInstrumentCollect = "finance.customer-instrument.collect";

    /// <summary>
    /// P2-f1a (SINAN-CEVAP 7555933914 items 1 and 2): endorsing a customer cheque / note to a supplier ("ciro") — the
    /// Finance owner's name (FinancePermissionNames, same string). Registered, not granted: the real-user mapping stays
    /// a human gate. Company-wide only. Not Critical: no source makes the endorsement a grant-time dual-control duty.
    /// </summary>
    public const string FinanceCustomerInstrumentEndorse = "finance.customer-instrument.endorse";

    /// <summary>
    /// P2-f1b given (own) cheque / promissory-note register (FNS-D134; SINAN-CEVAP 7555933914 item 3): the Finance
    /// owner's names (FinancePermissionNames, same strings). Registered, not granted: the real-user mapping stays a
    /// human gate. Company-wide only: the register belongs to the server-resolved company. Not Critical: no source
    /// makes issuing, paying or a status change a grant-time dual-control duty.
    /// </summary>
    public const string FinanceGivenInstrumentRead = "finance.given-instrument.read";
    public const string FinanceGivenInstrumentAmountRead = "finance.given-instrument.amount.read";
    public const string FinanceGivenInstrumentIssue = "finance.given-instrument.issue";
    public const string FinanceGivenInstrumentPay = "finance.given-instrument.pay";
    public const string FinanceGivenInstrumentStatusChange = "finance.given-instrument.status.change";

    /// <summary>
    /// Finance party ledger (cari hesap ekstresi): the Finance owner's names (FinancePermissionNames, same strings).
    /// Registration makes them measurable; it grants nothing — the user's decision of 2026-09-28 gives them only to
    /// the disposable fin01 browser actor, and the real-user mapping stays a human gate. Company-wide only: the
    /// ledger reads the server-resolved company's recorded facts. Not Critical: reads only; amounts are disclosed
    /// only with the amount name.
    /// </summary>
    public const string FinancePartyLedgerRead = "finance.party-ledger.read";
    public const string FinancePartyLedgerAmountRead = "finance.party-ledger.amount.read";

    /// <summary>
    /// FNS-SC32, KLN-D72/D76: separately authorized complete party balance transfer in the resolved company.
    /// Registered, not granted. Company-wide only; no new Critical classification or seeded assignment.
    /// </summary>
    public const string FinancePartyBalanceTransfersRecord = "finance.party-balance-transfers.record";

    /// <summary>
    /// İP-15 / FNS-D142: an employee enters, revises, submits and withdraws expense claims of the
    /// employee linked to their own ERP user (ASSUMPTION-IP15-EC-1). Registered, not granted. Company-wide only; not
    /// Critical; no seeded assignment.
    /// </summary>
    public const string FinanceExpenseClaimsSubmitOwn = "finance.expense-claims.submit-own";

    /// <summary>
    /// İP-15 / FNS-D142: finance enters, revises, submits and withdraws
    /// expense claims on behalf of any active employee and reads every claim (ASSUMPTION-IP15-EC-1). Registered, not
    /// granted. Company-wide only; not Critical; no seeded assignment.
    /// </summary>
    public const string FinanceExpenseClaimsManage = "finance.expense-claims.manage";

    /// <summary>
    /// İP-15 / FNS-D142: decides a submitted expense claim in Onaylarım. The
    /// decider is never the claim's employee user, enterer, reviser or submitter (the service enforces it); the second step
    /// and each step's roles come from the Settings approval matrix. Registered, not granted. Company-wide only. Not Critical.
    /// </summary>
    public const string FinanceExpenseClaimsApprove = "finance.expense-claims.approve";

    /// <summary>
    /// FX-F (FNS-D157, FNS-D156, FNS-D144): propose and decide an offset of a party's receivable open item against the same
    /// party account's payable open item; no money movement. The preparer never approves (service rule). Registered,
    /// not granted. Company-wide only; not Critical; no seeded assignment.
    /// </summary>
    public const string FinancePartyOffsetsPropose = "finance.party-offsets.propose";
    public const string FinancePartyOffsetsApprove = "finance.party-offsets.approve";

    /// <summary>
    /// AG-043 (FNS-D144, FNS-D157): link a supplier payment to the purchase order it is paid in advance for, and decide
    /// the system's proposal to offset that advance against the order's invoice (approve, partly or fully, or reject); no
    /// money movement. The preparer never decides (service rule). Registered, not granted. Company-wide only; not Critical;
    /// no seeded assignment.
    /// </summary>
    public const string FinanceSupplierAdvancesLink = "finance.supplier-advances.link";
    public const string FinanceSupplierAdvanceOffsetsApprove = "finance.supplier-advance-offsets.approve";

    /// <summary>
    /// FNS-D201 (E-41, FNS-D3, DEC-FIN-008): DBS lines (both directions) and their assignments. Read shows lines, usage and
    /// assignments; propose opens / re-limits / closes a line and assigns, settles or cancels an open item on it; approve
    /// decides a line proposal (the proposer never approves). No money movement. Registered, not granted. Company-wide
    /// only; not Critical; no seeded assignment.
    /// </summary>
    public const string FinanceDbsRead = "finance.dbs.read";
    public const string FinanceDbsPropose = "finance.dbs.propose";
    public const string FinanceDbsApprove = "finance.dbs.approve";

    /// <summary>
    /// FNS-D201 (E-42, FNS-D9, DEC-FIN-015): company credit cards. Read shows cards, usage, spends and statements; propose
    /// opens / re-limits / closes a card; approve decides a card proposal (the proposer never approves); record enters a
    /// spend, cancels it, creates a statement and links a recorded bank expense payment to it. No money movement of its
    /// own. Registered, not granted. Company-wide only; not Critical; no seeded assignment.
    /// </summary>
    public const string FinanceCompanyCardsRead = "finance.company-cards.read";
    public const string FinanceCompanyCardsPropose = "finance.company-cards.propose";
    public const string FinanceCompanyCardsApprove = "finance.company-cards.approve";
    public const string FinanceCompanyCardsRecord = "finance.company-cards.record";

    /// <summary>
    /// WP12 (FNS-D13/D52): reserve a bank statement import for a Finance bank account and parse its uploaded file into
    /// control lines (a line never creates a movement). Registered, not granted. Company-wide only; not Critical.
    /// </summary>
    public const string FinanceBankStatementsImport = "finance.bank-statements.import";

    /// <summary>WP12: read statement imports, lines and the exact match suggestions. Registered, not granted. Company-wide only.</summary>
    public const string FinanceBankStatementsRead = "finance.bank-statements.read";

    /// <summary>
    /// WP12 / FNS-D113: confirm a statement line as one recorded movement (the only way a match becomes final) and reverse
    /// a confirmed match with a reversal record. Registered, not granted. Company-wide only; not Critical.
    /// </summary>
    public const string FinanceBankStatementsMatch = "finance.bank-statements.match";

    /// <summary>FI04 independent read and amount disclosure; registration grants no user or role access.</summary>
    public const string FinanceOpenItemsRead = "finance.open-items.read";
    public const string FinanceOpenItemsAmountRead = "finance.open-items.amount.read";

    /// <summary>
    /// F-03 allocation commands. Registration makes the Finance owner's permission name available
    /// to endpoint authorization; it grants no role or user access.
    /// </summary>
    public const string FinanceAllocationWrite = "finance.allocation.write";

    /// <summary>
    /// F-03 allocation list/detail reads. Separate from create/release; registration grants no role
    /// or user access. Company-wide only because allocations have no narrower approved scope.
    /// </summary>
    public const string FinanceAllocationRead = "finance.allocation.read";

    /// <summary>
    /// Sales order drafts (SALES-API, #321): the Sales owner's names (SalesPermissionManifestV1, same
    /// strings). Registered, not granted: no seeded role and no user receives them; who holds them is a
    /// human gate. Company-wide only: a draft belongs to the server-resolved company and the routes filter
    /// by nothing narrower (as the Counterparty reads). Not Critical: a draft commits no stock, money or
    /// price (T28/T33 are out of scope) and grants no authority.
    /// </summary>
    public const string SalesDraftsCreate = "sales.drafts.create";

    /// <inheritdoc cref="SalesDraftsCreate"/>
    public const string SalesDraftsRead = "sales.drafts.read";

    /// <summary>
    /// SALES-A1 (Business #66 5737989917): the internal approval decision on a sales order draft
    /// (POST …/approval and …/rejection), the Sales owner's name (SalesPermissionManifestV1.OrdersApprove).
    /// Registered, not granted: no seeded role and no user receives it; who approves is a human gate
    /// (Sinan's persona decision 2026-09-19 names the Müdür, applied only by a later grant card).
    /// Company-wide only, like the draft names. Not Critical, as manufacturing.plans.approve: no source
    /// makes the approval a segregated duty (no maker≠checker, threshold or second person is decided),
    /// and an approved draft commits no stock, money or price.
    /// </summary>
    public const string SalesOrdersApprove = "sales.orders.approve";

    /// <summary>
    /// SALES-P (K3, Sinan #66 5748258299, closing 5745151414): writing a manual unit price or a discount
    /// on a sales order line, the Sales owner's name (SalesPermissionManifestV1.OrdersPriceWrite, same
    /// string). A SEPARATE name on purpose: <see cref="SalesDraftsCreate"/> does not confer it, so whoever
    /// may raise a draft does not thereby set its commercial terms. Registered, not granted: no seeded role
    /// and no user receives it; who prices is a human gate. Company-wide only, like the other Sales names.
    /// Not Critical — Critical is the grant-time dual-control set (identity governance and the bank account
    /// propose/approve pair), and no source makes pricing a segregated duty: no maker≠checker, no approval
    /// threshold and no second person is decided, and the module validates arithmetic only (scale, unit,
    /// 0..100) with no minimum price, margin floor or discount ceiling. If Sinan later wants a price grant
    /// to need two people, Critical is the lever and that is his decision, not one taken here.
    /// </summary>
    public const string SalesOrdersPriceWrite = "sales.orders.price.write";

    /// <summary>
    /// SALES-P2 (K3, Sinan #66 5748258299), the Sales owner's name (SalesPermissionManifestV1.OrdersPriceRead,
    /// same string). It governs DISCLOSURE, not reachability, and that is why it needed a name of its own:
    /// <see cref="SalesDraftsRead"/> already shows the row, so without a second name there would be no way to
    /// show a Sevkiyatçı the line while withholding its price — which Sinan's acceptance requires in those
    /// words ("Sevkiyatçıya fiyat/iskonto/tutar sızmaz"), and whose other half he states as "Sipariş onayının
    /// fiyat/tutar bağlamı ilgili dar fiyat okumasıyla sağlanır; bu maliyet/marj/banka sınırsız okuması
    /// değildir". A narrow read, then: the line's unit price, price unit and discount, and nothing adjacent —
    /// no cost, margin, bank or Finance read.
    /// <para>
    /// What a holder without it sees is not an omission but an ANSWER: the three commercial fields come back
    /// null beside a never-null <c>PriceDisclosure: Withheld</c>. The owner's contract carries the reason —
    /// an absent price cannot otherwise be told apart from a price of nothing, the same argument that made
    /// <c>canOpenLocationDetail</c> required (#377).
    /// </para>
    /// <para>
    /// Company-wide only, matching what the module actually asks: its disclosure check requires a grant that
    /// <c>IsCompanyWide</c>, so a site-scoped grant would be accepted at grant time and then silently never
    /// disclose. The set makes the catalogue refuse what the code would not honour.
    /// </para>
    /// <para>
    /// Not Critical, for the reason spelled out on <see cref="SalesOrdersPriceWrite"/>: Critical is the
    /// GRANT-TIME dual-control set, and no source makes seeing a price a segregated duty.
    /// </para>
    /// <para>
    /// REGISTERING IS NOT IMPLYING, and this row was checked against the opposite reading: holding
    /// <see cref="SalesOrdersPriceWrite"/> does not confer this name. Nothing here builds an implication —
    /// membership of <see cref="All"/> only makes the name KNOWN (the module throws 503 on an unregistered
    /// one rather than disclosing), and membership of <see cref="CompanyWideOnly"/> only narrows how it may
    /// be granted. The module asks for this name specifically. Whether a pricer should also see prices is a
    /// grant, and Sinan is silent on it, so it stays a human gate rather than a side effect.
    /// </para>
    /// </summary>
    public const string SalesOrdersPriceRead = "sales.orders.price.read";

    /// <summary>
    /// SAT-D250 (EK49) / SAT-D266 / SAT-D267 (EK52): disclose the S-05 sales margin (SAT-D247/SAT-D259 amount and percent, and the
    /// draft's non-persisted preview) on the line-pricing read (Sales owner name SalesPermissionManifestV1.OrdersMarginRead). Like
    /// <see cref="SalesOrdersPriceRead"/> it governs DISCLOSURE, not reachability: without it the read still answers and the margin
    /// block is withheld in the backend (SAT-D250 (3): not zero, not hidden only in the UI). Its own name: no other Sales name
    /// (the price read and write names included) confers it and it confers none. Registered, not granted: no seeded role and no
    /// real user receives it; SAT-D250's "yalnız Genel Müdür ve Admin" is a persona → grant mapping and stays a human gate.
    /// Company-wide only, like the other Sales names. Not Critical: no approved source adds grant-time dual control.
    /// </summary>
    public const string SalesOrdersMarginRead = "sales.orders.margin.read";

    /// <summary>
    /// AT-021: a separate maker-checker permission for the reasoned approval of current below-floor lines.
    /// It grants neither price write nor order approval and is never seeded to a real actor here.
    /// </summary>
    public const string SalesOrdersPriceFloorExceptionApprove = "sales.orders.price-floor-exception.approve";

    /// <summary>
    /// SAT-D2 / API-12: a separate permission for the reasoned approval of the current lines below their list price beyond the
    /// limit of the actor who set it, or priced without a list price (SAT-D34…D37, SAT-D42/D43; Sales owner name
    /// SalesPermissionManifestV1.OrdersDiscountExceptionApprove). It grants neither price write, order approval nor the
    /// price-floor exception approval. Registration grants nothing: no seeded role and no real user receives it; SAT-D37 names
    /// the Müdür persona, and the grant stays a human gate. Company-wide only, like the other Sales names. Not Critical.
    /// </summary>
    public const string SalesOrdersDiscountExceptionApprove = "sales.orders.discount-exception.approve";

    /// <summary>
    /// DEC-SAL-003 (KILITLI): moving the requested delivery dates of an order (POST …/{id}/delivery-schedule) without
    /// re-approval, audited — the Sales owner's name (<c>SalesPermissionManifestV1.OrdersDeliveryScheduleWrite</c>, same
    /// string). The literal is the owner's technical mapping, confirmed by the coordinator (technical names are not
    /// Sinan's, #66/5808295853 and #66/5811361336). A SEPARATE name because the decision gives the update to the
    /// planning/shipping role: <see cref="SalesDraftsCreate"/>, <see cref="SalesOrdersApprove"/> and the price names do
    /// not confer it, and it confers none of them. Registration grants nothing: no seeded role and no real user receives
    /// it; its only grant (user decision 2026-09-27) is the disposable s04 planner in the per-run browser database, and
    /// the real-user mapping stays a human gate. Company-wide only, like the other Sales names. Not Critical: no approved
    /// source adds grant-time dual control for it.
    /// </summary>
    public const string SalesOrdersDeliveryScheduleWrite = "sales.orders.delivery-schedule.write";

    /// <summary>
    /// DEC-SAL-005 / AT-007: cancel an approved order after its impact preview (Sales owner name
    /// SalesPermissionManifestV1.OrdersCancel). Its own name: create, approve, price and delivery-schedule names do not
    /// confer it, and it confers none of them. Registration grants nothing: its only grant (user decision 2026-09-27) is
    /// the disposable s04 canceller in the per-run browser database; the real-user mapping stays a human gate.
    /// Company-wide only, like the other Sales names. Not Critical: the user decided a single authorised person cancels
    /// (2026-09-27); no approved source adds grant-time dual control.
    /// </summary>
    public const string SalesOrdersCancel = "sales.orders.cancel";

    /// <summary>
    /// SINAN_KARARLARI_2026-10-21 No 30 / SAT-D12: force-close an approved order after its impact preview (Sales owner name
    /// SalesPermissionManifestV1.OrdersForceClose; the decision's own literal, separate from <see cref="SalesOrdersCancel"/>).
    /// Its own name: create, approve, price, delivery-schedule, quantity and cancel names do not confer it, and it confers none
    /// of them. Registration grants nothing: no seeded role and no real user receives it; the real-user mapping stays a human
    /// gate. Company-wide only, like the other Sales names. Not Critical: no approved source adds grant-time dual control.
    /// </summary>
    public const string SalesOrdersForceClose = "sales.orders.force-close";

    /// <summary>
    /// SAT-D32 / SAT-D168 (EK24) / SAT-D215 (EK37): close a "kapanmaya hazır" order on the user's action (Sales owner name
    /// SalesPermissionManifestV1.OrdersClose; no reason). Its own name: create, approve, cancel and force-close names do not
    /// confer it, and it confers none of them. Registration grants nothing: no seeded role and no real user receives it
    /// (SAT-D168/D188/D190 name the personas; the grant is a human gate). Company-wide only, like the other Sales names. Not
    /// Critical: no approved source adds grant-time dual control.
    /// </summary>
    public const string SalesOrdersClose = "sales.orders.close";

    /// <summary>
    /// SAT-D30 / SAT-D168 (EK24), SAT-D187–D190 (EK28): approve an over-delivery in the tolerance approval band (Sales owner
    /// name SalesPermissionManifestV1.OrdersOverDeliveryApprove). Its own name: no other Sales name confers it and it confers
    /// none. Registration grants nothing: no seeded role and no real user receives it; the persona mapping (Satış Uzmanı, Satış
    /// Müdürü, Genel Müdür, Admin) stays a human gate. Company-wide only, like the other Sales names. Not Critical: no approved
    /// source adds grant-time dual control. SAT-D216 (the shipper does not approve) is enforced by the Sales command.
    /// </summary>
    public const string SalesOrdersOverDeliveryApprove = "sales.orders.over-delivery.approve";

    /// <summary>
    /// API-07 / SAT-D153–SAT-D162 (EK21), EK55 SAT-D282 / EK56 SAT-D287: request a single-shipment risk
    /// exception for an order (Sales owner name SalesPermissionManifestV1.OrdersRiskExceptionRequest). Its own name: the draft
    /// read is NOT required and is not conferred; no other Sales name confers it and it confers none. Registration grants
    /// nothing: no seeded role and no real user receives it; the persona mapping (Sevkiyatçı, Satış Destek, Satış Uzmanı, Müdür,
    /// Admin) stays a human gate. Company-wide only, like the other Sales names. Not Critical: no approved source adds
    /// grant-time dual control.
    /// </summary>
    public const string SalesOrdersRiskExceptionRequest = "sales.orders.risk-exception.request";

    /// <summary>
    /// API-07 / SAT-D153–SAT-D162 (EK21), EK55 SAT-D282 / EK56 SAT-D287: approve or reject a single-shipment
    /// risk exception (Sales owner name SalesPermissionManifestV1.OrdersRiskExceptionApprove). Its own name: the request name
    /// does not confer it and it confers none. Registration grants nothing: no seeded role and no real user receives it; the
    /// persona mapping (Satış Uzmanı, Müdür, Admin) stays a human gate. Company-wide only. Not Critical. "The requester does not
    /// decide their own request" is enforced by the Sales command, not by the catalogue.
    /// </summary>
    public const string SalesOrdersRiskExceptionApprove = "sales.orders.risk-exception.approve";

    /// <summary>
    /// SAT-D17 / SAT-D168 (EK24), SAT-D214 / SAT-D215 / SAT-D216 (EK37): close one order line with a shortfall (Sales owner name
    /// SalesPermissionManifestV1.OrdersLineClose). Its own name: no other Sales name (the order close, force-close and over-delivery
    /// names included) confers it and it confers none. Registration grants nothing: no seeded role and no real user receives it;
    /// the persona mapping stays a human gate. Company-wide only. Not Critical: no approved source adds grant-time dual control.
    /// SAT-D216 (the shipper does not close their own line) is enforced by the Sales command.
    /// </summary>
    public const string SalesOrdersLineClose = "sales.orders.lines.close";

    /// <summary>
    /// SAT-D179 (EK25) / SAT-D251–SAT-D255 (EK50): write the source plan of an order's lines (Sales owner name
    /// SalesPermissionManifestV1.OrdersSourcePlanWrite). Its own name: no other Sales name confers it and it confers none.
    /// Registration grants nothing: no seeded role and no real user receives it; the persona mapping (SAT-D179 names Satış
    /// Destek, Satış Uzmanı, Müdür and Admin) stays a human gate. Company-wide only. Not Critical: no approved source adds
    /// grant-time dual control.
    /// </summary>
    public const string SalesOrdersSourcePlanWrite = "sales.orders.source-plan.write";

    /// <summary>
    /// API-20 / API-21 (plan §3.2, S-01; delegation No 160, 161): the sales request names — record, read, and decide (approve
    /// or reject) a request (Sales owner names SalesPermissionManifestV1.RequestsWrite / RequestsRead / RequestsApprove, same
    /// strings). Each its own name: none confers another or any order name, and no order name confers them. Registration
    /// grants nothing: no seeded role and no real user receives them; the real-user mapping stays a human gate. Company-wide
    /// only, like the other Sales names. Not Critical: no approved source adds grant-time dual control.
    /// </summary>
    public const string SalesRequestsWrite = "sales.requests.write";

    /// <inheritdoc cref="SalesRequestsWrite"/>
    public const string SalesRequestsRead = "sales.requests.read";

    /// <inheritdoc cref="SalesRequestsWrite"/>
    public const string SalesRequestsApprove = "sales.requests.approve";

    /// <summary>
    /// API-22 / API-23 / API-24 (plan §3.2, S-01; delegation No 162, 163): the sales quote names — record/revise/lose (and, with
    /// SalesDraftsCreate, convert) a quote, and read quotes (Sales owner names SalesPermissionManifestV1.QuotesWrite / QuotesRead,
    /// same strings). Neither confers another Sales name. Registered, not granted: no seeded role and no real user receives
    /// them. Company-wide only, like the other Sales names. Not Critical: no approved source adds grant-time dual control.
    /// </summary>
    public const string SalesQuotesWrite = "sales.quotes.write";

    /// <inheritdoc cref="SalesQuotesWrite"/>
    public const string SalesQuotesRead = "sales.quotes.read";

    /// <summary>
    /// SAT-D24 / SAT-D44: approving the conversion of an EXPIRED sales quote's current revision (Sales owner name
    /// SalesPermissionManifestV1.QuotesExpiredConversionApprove, same string). Its own name: the quote write, draft create and
    /// order approval names do not confer it, and it confers none of them. SAT-D44 lets its holder approve a quote they
    /// created or revised (an explicit P6 exception for this approval only). Registered, not granted: no seeded role and no
    /// real user receives it; the grant is a human gate. Company-wide only, like the other Sales names. Not Critical.
    /// </summary>
    public const string SalesQuotesExpiredConversionApprove = "sales.quotes.expired-conversion.approve";

    /// <summary>
    /// API-31 (plan §3.3, S-08 "Faturaya Hazır"; DEC-SAL-006, AT-055): read the posted sales shipment shares grouped for a later
    /// invoice (Sales owner name SalesPermissionManifestV1.InvoicesRead, same string). Its own name: no order, price or other Sales
    /// name confers it and it confers none of them. Registered, not granted: no seeded role and no real user receives it; the grant
    /// is a human gate. Company-wide only, like the other Sales names. Not Critical: no approved source adds grant-time dual control.
    /// </summary>
    public const string SalesInvoicesRead = "sales.invoices.read";

    /// <summary>
    /// S5 API-32 (Fatura çekirdeği 1; SAT-D7, SAT-D202): prepare a sales invoice draft from approved shipment shares (Sales owner
    /// name SalesPermissionManifestV1.InvoicesWrite, same string). SAT-D202 names who prepares (Muhasebe, Muhasebe Müdürü, Genel
    /// Müdür, Admin; Satış sees but does not prepare); the mapping to real users is a grant and a human gate. Its own name: no
    /// order, price or invoice-read name confers it and it confers none of them (the draft's amounts additionally need
    /// sales.orders.price.read). Registered, not granted: no seeded role and no real user receives it. Company-wide only, like
    /// the other Sales names. Not Critical: a draft moves no money; approval (API-33) and finalisation (API-36) are their own names.
    /// </summary>
    public const string SalesInvoicesWrite = "sales.invoices.write";

    /// <summary>
    /// S5 API-33 (Fatura çekirdeği 2; SAT-D88, SAT-D204): approve or reject a submitted sales invoice (Sales owner name
    /// SalesPermissionManifestV1.InvoicesApprove, same string). Its own name: the invoice write, read and order names do not
    /// confer it and it confers none of them. Registered, not granted: no seeded role and no real user receives it (who approves
    /// is a grant and a human gate). Company-wide only. Not Critical: the approval moves no money; the finalisation (API-36) is its
    /// own name. "Hazırlayan onaylayan olamaz" is a service/domain rule (the preparer and the submitter never decide), not a
    /// property of this name.
    /// </summary>
    public const string SalesInvoicesApprove = "sales.invoices.approve";

    /// <summary>
    /// S5 API-35 (Fatura çekirdeği 3; SAT-D89, SAT-D106, SAT-D229): match an approved sales invoice with the official document
    /// (Sales owner name SalesPermissionManifestV1.InvoicesMatch, same string). Its own name: the invoice write, read and approve
    /// names and the order names do not confer it and it confers none of them. Registered, not granted: no seeded role and no
    /// real user receives it (who matches is a grant and a human gate). Company-wide only. Not Critical: the match writes no
    /// money, stock or Finance data (EK20); the finalisation (API-36) is its own name. Approving a difference above the tolerance
    /// additionally needs sales.invoices.approve and is never the preparer's (a service/domain rule, not a property of this name).
    /// </summary>
    public const string SalesInvoicesMatch = "sales.invoices.match";

    /// <summary>
    /// S5 API-36 (Fatura çekirdeği 4; SAT-D208, Sinan S6): finalise a matched sales invoice and re-drive its Finance hand-off (Sales owner
    /// name SalesPermissionManifestV1.InvoicesFinalize, same string). Its own name: the invoice write, read, approve and match names and
    /// the order names do not confer it and it confers none of them. Registered, not granted: no seeded role and no real user receives
    /// it (who finalises is a grant and a human gate). Company-wide only. Not Critical (SAT-D249, SINAN_KARARLARI_2026-11-09_SATIS_EK49.md,
    /// replaces SAT-D235 (1)): it stays a normal permission. No segregation of duties at finalisation (SAT-D235 (2): the preparer,
    /// approver or matcher may finalise when granted; KLN-D17 still applies to the 120 voucher).
    /// </summary>
    public const string SalesInvoicesFinalize = "sales.invoices.finalize";

    /// <summary>
    /// S5 API-34 (SAT-D236, SAT-D244, SAT-D248): export the finalised sales invoices of a date range as one file for Muhasebe (Sales
    /// owner name SalesPermissionManifestV1.InvoicesExport, same string). It only produces a file: no official outbound connection
    /// (GIB, integrator, Mikro) is opened (DEC-INT-001, DEC-FIN-003). Its own name: the invoice read, write, approve, match and finalise
    /// names do not confer it and it confers none of them; the file's amounts additionally need sales.orders.price.read (SAT-D238).
    /// Registered, not granted: no seeded role and no real user receives it (who exports is a grant and a human gate, EK47 Sinirlar).
    /// Company-wide only. Not Critical: a read moves nothing.
    /// </summary>
    public const string SalesInvoicesExport = "sales.invoices.export";

    /// <summary>
    /// API-41 / API-42 (plan §3.4, UI-80; KPI No 124, No 25, SAT-D25): read the Sales reports — open order quantities, lost
    /// quotes and the invoice-to-order price variance (Sales owner name SalesPermissionManifestV1.ReportsRead, same string). Its
    /// own name: no order, quote, invoice or price name confers it and it confers none of them (an amount in a report still needs
    /// sales.orders.price.read). Registered, not granted: no seeded role and no real user receives it; the grant is a human gate.
    /// Company-wide only, like the other Sales names. Not Critical: a read moves nothing and no source adds grant-time dual control.
    /// </summary>
    public const string SalesReportsRead = "sales.reports.read";

    /// <summary>
    /// API-40 (EK57 SAT-D288…D291, EK58 SAT-D292…D294): read recorded customer return invoices (Sales owner name
    /// SalesPermissionManifestV1.ReturnsRead, same string). Its own name: no invoice name confers it and it confers none of them; the
    /// amounts additionally need sales.orders.price.read. Registered, not granted: no seeded role and no real user receives it; the
    /// grant is a human gate. Company-wide only. Not Critical: a read moves nothing.
    /// </summary>
    public const string SalesReturnsRead = "sales.returns.read";

    /// <summary>
    /// API-40 (SAT-D288, SAT-D290 (2)): record the customer's return invoice against a finalised sales invoice and send it for
    /// approval (Sales owner name SalesPermissionManifestV1.ReturnsWrite, same string). Registered, not granted (human gate).
    /// Company-wide only. Not Critical: no Critical source names it; a user decision may change that.
    /// </summary>
    public const string SalesReturnsWrite = "sales.returns.write";

    /// <summary>
    /// API-40 (SAT-D290 (3)): approve a pending customer return; the preparer and the submitter are refused by the Sales service (a
    /// service rule, not a catalogue rule). Sales owner name SalesPermissionManifestV1.ReturnsApprove, same string. Registered, not
    /// granted (human gate). Company-wide only. Not Critical: no Critical source names it; a user decision may change that.
    /// </summary>
    public const string SalesReturnsApprove = "sales.returns.approve";

    /// <summary>
    /// API-40 (SAT-D291, SAT-D294): finalise an approved customer return and report it to Finance; refused (503) while no Finance
    /// reversal port is wired. Sales owner name SalesPermissionManifestV1.ReturnsFinalize, same string. Registered, not granted
    /// (human gate). Company-wide only. Not Critical: no Critical source names it; a user decision may change that.
    /// </summary>
    public const string SalesReturnsFinalize = "sales.returns.finalize";

    /// <summary>
    /// S-11 (SAT-D28, NS-13): read recorded sales contracts — payment plan, discount rules and clauses (Sales owner name
    /// SalesPermissionManifestV1.ContractsRead, same string). Its own name: no order or invoice name confers it. Registered, not
    /// granted: no seeded role and no real user receives it; the grant is a human gate. Company-wide only. Not Critical: a read
    /// moves nothing.
    /// </summary>
    public const string SalesContractsRead = "sales.contracts.read";

    /// <summary>
    /// S-11 (SAT-D28, NS-13): record a sales contract with its installment payment plan and discount rules (Sales owner name
    /// SalesPermissionManifestV1.ContractsWrite, same string). A discount above the configured limit (or any discount while no
    /// limit is configured, SAT-D346) waits for an authorized approval. Registered, not granted (human gate). Company-wide only.
    /// Not Critical: no Critical source names it; a user decision may change that.
    /// </summary>
    public const string SalesContractsWrite = "sales.contracts.write";

    /// <summary>
    /// S-11 (NS-13, SAT-D346): approve or reject a contract's discount that needs approval; the contract's creator is refused by
    /// the Sales service (a service rule, not a catalogue rule). Sales owner name SalesPermissionManifestV1.ContractsDiscountApprove,
    /// same string. Registered, not granted (human gate). Company-wide only. Not Critical: no Critical source names it; a user
    /// decision may change that.
    /// </summary>
    public const string SalesContractsDiscountApprove = "sales.contracts.discount.approve";

    /// <summary>
    /// R6 / AG-110: approve or reject a proposed increase of a contract's commitment (bağlantı); the proposer never decides it
    /// (a service rule, not a catalogue rule). Sales owner name SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove, same
    /// string. Registered, not granted (human gate). Company-wide only. Not Critical, like the other Sales approvals.
    /// </summary>
    public const string SalesContractsCommitmentIncreaseApprove = "sales.contracts.commitment.increase.approve";

    /// <summary>
    /// DEC-SAL-002 / AT-023: revise an approved order's line quantities into a new revision that needs re-approval (Sales
    /// owner name SalesPermissionManifestV1.OrdersQuantityWrite). Its own name: create, approve, price, delivery-schedule
    /// and cancel names do not confer it. Registration grants nothing: its only grant (user decision 2026-09-28) is the
    /// disposable s04 preparer in the per-run browser database; the real-user mapping stays a human gate. Company-wide
    /// only, like the other Sales names. Not Critical: the revision itself returns to the approval flow.
    /// </summary>
    public const string SalesOrdersQuantityWrite = "sales.orders.quantity.write";

    /// <summary>
    /// API-04 (DEC-SAL-002, DEC-SAL-008): revise an order's header — customer account, currency, due terms (vade), sales owner
    /// and delivery references — into a new revision that needs re-approval (Sales owner name
    /// SalesPermissionManifestV1.OrdersHeaderWrite, same string). Its own name: create, approve, price, quantity, schedule and
    /// cancel names do not confer it and it confers none of them. SAT-D538 (Soru 12, v13 "siparişi düzenleyebilen kişi"): the same
    /// name also converts an approved credit order to cash (peşine çevirme, with a required reason; no way back). Registered, not
    /// granted: no seeded role and no real user receives it; the grant is a human gate. Company-wide only, like the other Sales
    /// names. Not Critical for the header revision: the revision itself returns to the approval flow. The cash conversion does NOT
    /// return to approval: it is recorded once (no way back) with a required reason and an audit record, and it only makes the order
    /// stricter (from then on the payment gate decides every vehicle). Whether that use should be Critical is a human decision,
    /// reported, not chosen here.
    /// </summary>
    public const string SalesOrdersHeaderWrite = "sales.orders.header.write";

    /// <summary>
    /// Q9: records the customer's acceptance of the current internally approved Sales order revision. Its own
    /// name: draft read, create, internal approval and quantity write do not confer it. Registration grants
    /// nothing; only the disposable s04 acceptance actor receives it in that run database. Company-wide only,
    /// like the other Sales commands. Not Critical: no approved source adds grant-time dual control.
    /// </summary>
    public const string SalesOrdersCustomerAcceptanceRecord = "sales.orders.customer-acceptance.record";

    /// <summary>
    /// LOG-4a (Business #66 5737790175: the loading instruction on approved order lines, one stock effect): the
    /// Logistics owner's names (LogisticsPermissionManifestV1), the backend owners' technical mapping (Business
    /// #254 5654539215) recorded and confirmed by the coordinator (#66 5743488059). Registered, not granted: no
    /// role, seed or user receives them here (Sinan #66 5738113623 §4: personas deny-first, no real
    /// assignment). Company-wide only: an instruction names the company's customer and order lines. Not
    /// Critical: no source makes any of them a segregated duty (no maker≠checker, threshold or second person
    /// is decided); a loaded share is a record-type name, as manufacturing.facts.record.
    /// </summary>
    public const string LogisticsLoadingInstructionsCreate = "logistics.loading-instructions.create";

    /// <inheritdoc cref="LogisticsLoadingInstructionsCreate"/>
    public const string LogisticsLoadingInstructionsRead = "logistics.loading-instructions.read";

    /// <inheritdoc cref="LogisticsLoadingInstructionsCreate"/>
    public const string LogisticsLoadsRecord = "logistics.loads.record";

    /// <inheritdoc cref="LogisticsLoadingInstructionsCreate"/>
    public const string LogisticsShipmentsRecord = "logistics.shipments.record";

    /// <summary>
    /// SAT-D417, direct user answer transferred at #1189/6963301286 (GOV-D16): approve a separately recorded plan-excess share.
    /// Company-wide registration only. The Sales manager assignment is a human grant; no role or Critical class is assigned.
    /// This name does not confer load, shipment, general Logistics read or physical quantity override authority.
    /// </summary>
    public const string LogisticsShipmentPlanExcessApprove = "logistics.shipments.plan-excess.approve";

    /// <inheritdoc cref="LogisticsLoadingInstructionsCreate"/>
    public const string LogisticsDeliveriesRecord = "logistics.deliveries.record";

    /// <inheritdoc cref="LogisticsLoadingInstructionsCreate"/>
    public const string LogisticsWeighingsRecord = "logistics.weighings.record";
    /// <summary>STK-S3 / LOJ-D13 / SAT-D378: registered reasoned weighing correction; no grant or Critical classification.</summary>
    public const string LogisticsWeighingsCorrect = "logistics.weighings.correct";

    /// <summary>
    /// AT-055: prepare a dispatch-note (irsaliye) DRAFT from an issued instruction's definite shipments (LogisticsPermissionManifestV1;
    /// L-08). Its own name, aliasing no other. Registered, not granted: no role, seed or user receives it here. Company-wide only.
    /// Not Critical.
    /// </summary>
    public const string LogisticsDispatchNotesCreate = "logistics.dispatch-notes.create";

    /// <summary>
    /// AT-055 (user decision 2026-09-30): approve (finalise) a dispatch-note draft — the company's gap-free system number is assigned
    /// on approval — and record the official e-İrsaliye number of an approved note (LogisticsPermissionManifestV1). Its own name.
    /// No DEC-* documents a maker-checker rule for the irsaliye, so the preparer is not barred from approving
    /// (ASSUMPTION-AT055-APPROVER); segregating the duties is a grant decision. Registered, not granted: no role, seed or user
    /// receives it here. Company-wide only. Not Critical: no approved source adds grant-time dual control for this name.
    /// </summary>
    public const string LogisticsDispatchNotesApprove = "logistics.dispatch-notes.approve";

    /// <summary>
    /// AT-055 (user decision 2026-09-30): cancel a draft or an approved dispatch note with a reason — never a delete; the
    /// cancellation releases its shipments for a new note (LogisticsPermissionManifestV1). Its own name. Registered, not granted.
    /// Company-wide only. Not Critical.
    /// </summary>
    public const string LogisticsDispatchNotesCancel = "logistics.dispatch-notes.cancel";

    /// <summary>STK-S8 owner names: registration only, company scoped; no grant or Critical classification.</summary>
    public const string LogisticsTransferOutgoingDocumentsRead = "logistics.transfer-outgoing-documents.read";
    public const string LogisticsTransferDeparturesRecord = "logistics.transfer-departures.record";

    /// <summary>
    /// F-020 (LOJ-D6..D8): cancel a loading instruction with a reason (LogisticsPermissionManifestV1) while no shipment is recorded —
    /// never a delete. Its own name. Registered, not granted (grant is a human gate). Company-wide only. Not Critical.
    /// </summary>
    public const string LogisticsLoadingInstructionsCancel = "logistics.loading-instructions.cancel";

    /// <summary>Customer-return reads. Registered, not granted; company-wide only.</summary>
    public const string LogisticsCustomerReturnsRead = "logistics.customer-returns.read";

    /// <summary>Requests a physical customer return against an exact delivered share. Registered, not granted; company-wide only.</summary>
    public const string LogisticsCustomerReturnsRequest = "logistics.customer-returns.request";

    /// <summary>Decides a pending customer return. Registered, not granted; company-wide only.</summary>
    public const string LogisticsCustomerReturnsDecision = "logistics.customer-returns.decision";

    /// <summary>AG-081: ask to cancel an uninvoiced definite shipment.</summary>
    public const string LogisticsShipmentCancellationsRequest = "logistics.shipment-cancellations.request";

    /// <summary>AG-081: approve or reject that request; the domain still requires a different actor.</summary>
    public const string LogisticsShipmentCancellationsDecision = "logistics.shipment-cancellations.decision";

    /// <summary>
    /// STK-S24 (SAT-D319..D325, SAT-D340..D344): record a dispatch note's sales weighing difference (theoretical ↔ scale bands,
    /// physical cover, the excess rule) — LogisticsPermissionManifestV1. Its own name. Registered, not granted (grant is a human
    /// gate). Company-wide only. Not Critical.
    /// </summary>
    public const string LogisticsWeighingDifferencesRecord = "logistics.weighing-differences.record";

    /// <summary>
    /// STK-S24 (SAT-D320 (1), SAT-D321 (1)–(2)): approve a weighing difference at or above the rate. The decision names the Satış
    /// Müdürü; who holds the name is a grant (human gate). The domain still refuses whoever entered the weighing or a shipment.
    /// Registered, not granted. Company-wide only. Not Critical.
    /// </summary>
    public const string LogisticsWeighingDifferencesApprove = "logistics.weighing-differences.approve";

    /// <summary>STK-S24: read weighing-difference records of the context company. Registered, not granted. Company-wide only. Not Critical.</summary>
    public const string LogisticsWeighingDifferencesRead = "logistics.weighing-differences.read";

    /// <summary>
    /// AT-025: the operations work list's two SEPARATE section reads (LogisticsPermissionManifestV1) — the sales section (L-01) and
    /// the purchase section (L-09), each its own name so that neither implies the other (Sinan #66 5738113623 §4: each read its own
    /// name, deny-first). Registered, not granted: no role, seed or user receives them here. Company-wide only. Not Critical.
    /// </summary>
    public const string LogisticsOperationsSalesWorkRead = "logistics.operations-work.sales.read";

    /// <inheritdoc cref="LogisticsOperationsSalesWorkRead"/>
    public const string LogisticsOperationsPurchaseWorkRead = "logistics.operations-work.purchase.read";

    /// <summary>
    /// PUR-4a (Business #66 5737790175: the purchase supply link of the core chain): the Purchasing owner's names
    /// (PurchasingPermissionManifestV1), the backend owners' technical mapping (Business #254 5654539215) recorded
    /// and confirmed by the coordinator (#66 5743488059). Read, create and approve are separate names so that
    /// entering and approving can be different personas (Sinan #66 5738113623 §4: deny-first, read and write
    /// apart); purchase requests use the create/read names (the owner's ASSUMPTION-PUR4-1). Registered, not
    /// granted: no role, seed or user receives them here. Company-wide only: an order names the company's
    /// supplier account. Not Critical (#66 5743488059): no source makes the approval a segregated duty (no
    /// maker≠checker, threshold or second person is decided).
    /// </summary>
    public const string PurchasingOrdersCreate = "purchasing.orders.create";

    /// <inheritdoc cref="PurchasingOrdersCreate"/>
    public const string PurchasingOrdersRead = "purchasing.orders.read";

    /// <inheritdoc cref="PurchasingOrdersCreate"/>
    public const string PurchasingOrdersApprove = "purchasing.orders.approve";

    /// <summary>Records a physical receipt; registered separately from order create/read/approve and grants nothing.</summary>
    public const string PurchasingGoodsReceiptsRecord = "purchasing.goods-receipts.record";

    /// <summary>Reviews actual unordered material invoice facts; registered only, never a payment or grant.</summary>
    public const string PurchasingUnorderedCommercialReviewDecide = "purchasing.unordered-commercial-review.decide";

    /// <summary>ALS-D133: independent actual service acceptance control. Company-wide, not Critical.
    /// Registered, not granted; conveys no receipt recording, invoice, payment or general catalogue read.</summary>
    public const string PurchasingUnorderedServiceControlDecide = "purchasing.unordered-service-control.decide";

    /// <summary>
    /// A1-1 (plan API-01; ALS-D2, No.161 §1): the purchase manager approves a submitted purchase request or rejects a
    /// submitted/approved one — the Purchasing owner's name (PurchasingPermissionManifestV1.RequestsApprove), apart from
    /// entering and from order approval; neither confers the other. Maker ≠ checker (ALS-D2) is enforced by the Purchasing
    /// service on the command, not through this catalogue. Registered, not granted: no role, seed or user receives it here.
    /// Company-wide only. Not Critical.
    /// </summary>
    public const string PurchasingRequestsApprove = "purchasing.requests.approve";

    /// <summary>
    /// A1-1b (plan API-01b; ALS-D46, ALS-D47): the preparer or submitter withdraws their Submitted purchase request with a reason — the
    /// Purchasing owner's name (PurchasingPermissionManifestV1.RequestsWithdraw), apart from entering and from the
    /// manager's decision; neither confers the other. "Only the preparer or submitter" is enforced by the Purchasing service on the
    /// command, not through this catalogue. Registered, not granted: no role, seed or user receives it here (only SENTETIK
    /// browser-suite personas in disposable stacks). Company-wide only. Not Critical.
    /// </summary>
    public const string PurchasingRequestsWithdraw = "purchasing.requests.withdraw";

    /// <summary>
    /// A1-3 (plan API-10; No.161 §2): cancel the whole not-yet-accepted remainder of an APPROVED purchase order with a reason, and
    /// read its impact preview — the Purchasing owner's name (PurchasingPermissionManifestV1.OrdersCancel), apart from entering,
    /// approving and receiving; none confers another. ALS-D66 (EK10, Sinan 2026-11-03): it is proposed to the approvers of
    /// ALS-D53 — Satın Alma Müdürü, Genel Müdür, Admin — and not to the Satın Alma Uzmanı; ALS-D67: one step with a reason and
    /// an audit record, no second approval. The proposal is not a grant: no role, seed or user receives it here (only SENTETIK
    /// browser-suite personas in disposable stacks); the persona card and any real grant stay a human gate. Company-wide only.
    /// Not Critical.
    /// </summary>
    public const string PurchasingOrdersCancel = "purchasing.orders.cancel";

    /// <summary>
    /// A2a-1 (PRS-02; the Purchasing owner's name, PurchasingPermissionManifestV1.OrdersPriceRead): see a purchase order's prices —
    /// the line's unit price, price unit, discount, net unit price and line amount, and nothing adjacent (no cost, margin, bank or
    /// Finance read). Like <see cref="SalesOrdersPriceRead"/> it governs DISCLOSURE, not reachability: <see cref="PurchasingOrdersRead"/>
    /// already shows the order, and the persona card's Sevkiyatçı (depo/kabul) holds that read but "fiyatları göremez"; without
    /// this name the price fields come back null beside a never-null <c>PriceDisclosure: Withheld</c>. Writing a price is measured
    /// with <see cref="PurchasingOrdersCreate"/> (ALS-D60 yorum) and does not confer this name. Sinan (#66 6704170096): Satın Alma
    /// Uzmanı, Satın Alma Müdürü, Genel Müdür, Admin, Muhasebe, Muhasebe Müdürü, Satış Destek and Satış Uzmanı hold it, the
    /// Sevkiyatçı does not — recorded for the persona card only. Registered, not granted: no role, seed or user receives it here;
    /// the grant is a human gate. Company-wide only (the module asks for a company-wide grant).
    /// Not Critical: no source makes seeing a price a segregated duty.
    /// </summary>
    public const string PurchasingOrdersPriceRead = "purchasing.orders.price.read";

    /// <summary>
    /// A3 API-30 (ALS-D94, EK16; plan API-12/API-17 name): revise an existing purchase order — today only a line's delivery
    /// schedule (termin dilimleri), which on an APPROVED order needs no re-approval when the total and the price stay (ALS-D94);
    /// the header/line revision with Rev+1 and re-approval (ALS-D9, API-12) and the breakdown (API-17) take the same name when
    /// they come. The Purchasing owner's name (PurchasingPermissionManifestV1.OrdersRevise), apart from entering, approving,
    /// receiving and cancelling; none confers another. Sinan (#66 6824883445): no other name is opened for the schedule.
    /// Registered, not granted: no role, seed or user receives it here (only SENTETIK browser-suite personas in disposable
    /// stacks); the persona card and any real grant stay a human gate. Company-wide only. Not Critical.
    /// </summary>
    public const string PurchasingOrdersRevise = "purchasing.orders.revise";

    /// <summary>
    /// API-11 (ALIS_F017 v1 §3.6, ALS-D10/D12/D87; plan API-11 name): close the unaccepted remainder of an APPROVED purchase order's
    /// general line (eksik teslim kapanışı) and reopen it. The Purchasing owner's name (PurchasingPermissionManifestV1.OrdersClose),
    /// apart from entering, approving, receiving, cancelling and revising; none confers another. When future allocations exist on
    /// the line, the release name is measured beside it (§3.5/§3.6, F17-4). Registered, not granted: no role, seed or user receives
    /// it here (only SENTETIK browser-suite personas in disposable stacks); the persona card and any real grant stay a human gate.
    /// Company-wide only. Not Critical.
    /// </summary>
    public const string PurchasingOrdersClose = "purchasing.orders.close";

    /// <summary>
    /// ALC-S16 (F-027, KLN-D45): approve or reject a bulk goods receipt whose total kg differs from the order line outside the Ayarlar
    /// tolerance (or with no tolerance set). The Purchasing owner's name (PurchasingPermissionManifestV1.GoodsReceiptsApproveVariance),
    /// apart from recording a receipt; neither confers the other, and the batch's preparer never decides it (hazırlayan ≠ onaylayan).
    /// Registered, not granted: no role, seed or user receives it here; any real grant stays a human gate. Company-wide only. Not Critical.
    /// </summary>
    public const string PurchasingGoodsReceiptsApproveVariance = "purchasing.goods-receipts.approve-variance";

    /// <summary>
    /// ALS-D116, W5-5.1: overdelivery approval is independent of order approval and variance approval.
    /// Company-wide, not Critical. Registered only; no persona, role or user receives a grant here.
    /// </summary>
    public const string PurchasingGoodsReceiptsApproveOverdelivery = "purchasing.goods-receipts.approve-overdelivery";

    /// <summary>
    /// ALC-S3 (F-017 F17-4, ALS-D83/D85): release a sales line's future supply allocation on a purchase line from the Purchasing
    /// screen (bağ düşürme), and — together with the cancel or close name — release the linked allocations while cancelling an
    /// order's remainder or closing a line. The Purchasing owner's name (PurchasingPermissionManifestV1.FutureAllocationRelease);
    /// apart from cancelling and closing, neither confers the other. Registered, not granted: no role, seed or user receives it
    /// here; any real grant stays a human gate. Company-wide only. Not Critical.
    /// </summary>
    public const string PurchasingFutureAllocationRelease = "purchasing.future-allocation.release";

    /// <summary>
    /// ALC-S5 (B-19; SAT-D306): records a return to supplier of one received label (stock leaves at the original purchase line's
    /// unit cost). The cost exception decision is NOT this permission: it uses <see cref="PurchasingOrdersApprove"/> (SAT-D396).
    /// Registered, not granted: no role, seed or user receives it here; any real grant stays a human gate. Company-wide only. Not Critical.
    /// </summary>
    public const string PurchasingSupplierReturnsRecord = "purchasing.supplier-returns.record";

    /// <summary>ALS-D7/D8/D44/D64 incoming-invoice operation names. Registration only; no grant, role or activation.</summary>
    public const string PurchasingInvoicesRead = "purchasing.invoices.read";
    public const string PurchasingInvoicesImport = "purchasing.invoices.import";
    public const string PurchasingInvoicesMatch = "purchasing.invoices.match";
    public const string PurchasingInvoicesApproveVariance = "purchasing.invoices.approve-variance";
    public const string PurchasingInvoicesFinalize = "purchasing.invoices.finalize";

    /// <summary>
    /// AG-080 (Q-20261222-06): the supplier return invoice — prepare (open, calculate again, cancel), approve, and finalise with the
    /// official document. Three apart names; none confers another and the preparer never approves its own document. Registered, not
    /// granted: no role, seed or user receives them here; any real grant stays a human gate. Company-wide only. Not Critical.
    /// </summary>
    public const string PurchasingSupplierReturnInvoicesPrepare = "purchasing.supplier-return-invoices.prepare";

    /// <inheritdoc cref="PurchasingSupplierReturnInvoicesPrepare"/>
    public const string PurchasingSupplierReturnInvoicesApprove = "purchasing.supplier-return-invoices.approve";

    /// <inheritdoc cref="PurchasingSupplierReturnInvoicesPrepare"/>
    public const string PurchasingSupplierReturnInvoicesFinalize = "purchasing.supplier-return-invoices.finalize";

    /// <summary>
    /// AG-031 (ALS-D140, ALS-D136): one line of a purchase order is decided by its own approver — a department's responsible person, and the
    /// general manager with the second manager. Neither confers the other or the whole-order approval; who the person is belongs to the
    /// company's setting. Registered, not granted: no role, seed or user receives them here. Company-wide only. Not Critical.
    /// </summary>
    public const string PurchasingOrderLinesApproveDepartment = "purchasing.orders.lines.approve-department";

    /// <inheritdoc cref="PurchasingOrderLinesApproveDepartment"/>
    public const string PurchasingOrderLinesApproveInvestment = "purchasing.orders.lines.approve-investment";

    /// <summary>
    /// ACC-V0a: the Accounting owner's names (AccountingPermissionManifestV1), the backend owners' technical mapping
    /// (Business #254 5654539215) recorded and confirmed by the coordinator (#66 5743488059). Each read is its own
    /// narrow name and writing is apart from reading (Sinan #66 5738113623 §4); approving a period opening is for a
    /// person other than its preparer (Ö4, #66 5722637822), which the Accounting service enforces on the command, not
    /// through this catalogue. Registered, not granted: no role, seed or user receives them here. Company-wide only:
    /// a period belongs to its company. Not Critical (#66 5743488059).
    /// </summary>
    public const string AccountingPeriodsRead = "accounting.periods.read";

    /// <inheritdoc cref="AccountingPeriodsRead"/>
    public const string AccountingPeriodsPropose = "accounting.periods.propose";

    /// <inheritdoc cref="AccountingPeriodsRead"/>
    public const string AccountingPeriodsApprove = "accounting.periods.approve";

    /// <inheritdoc cref="AccountingPeriodsRead"/>
    public const string AccountingPeriodsClose = "accounting.periods.close";

    /// <summary>
    /// ROL-D12 (SINAN_KARARLARI_2026-11-22_ROL_YETKI.md): reopening a closed period is its own permission, apart from
    /// approving a period opening (<see cref="AccountingPeriodsApprove"/>). The approval that reopens a period requires
    /// this name; proposing a reopening keeps <see cref="AccountingPeriodsPropose"/> and the maker-checker rule stays in the
    /// Accounting service. The decision names only the General Manager as holder; the grant is a human gate. Registered,
    /// not granted: no role, seed or user receives it here, so the reopening approval is closed (403) until a person
    /// grants it. Company-wide only (a period belongs to its company). Not Critical (W5-3.1 reading for new names).
    /// </summary>
    public const string AccountingPeriodsReopen = "accounting.periods.reopen";

    /// <inheritdoc cref="AccountingPeriodsRead"/>
    public const string AccountingJournalsRead = "accounting.journals.read";

    /// <inheritdoc cref="AccountingPeriodsRead"/>
    public const string AccountingPostingQueuesRead = "accounting.posting-queues.read";

    /// <summary>
    /// ACC-V1 normal journal draft actions. Registration makes the Accounting owner's exact names
    /// measurable and grants nothing. Both are company-wide because a draft belongs to the
    /// server-resolved company and has no narrower scope dimension. They are not Critical: the
    /// approved normal-journal policy permits a narrowly authorized preparer to approve their own
    /// normal draft; reversal, period and money maker-checker boundaries are unchanged.
    /// </summary>
    public const string AccountingNormalJournalDraftCreate = "accounting.normal-journal.draft.create";

    /// <inheritdoc cref="AccountingNormalJournalDraftCreate"/>
    public const string AccountingNormalJournalDraftApprove = "accounting.normal-journal.draft.approve";

    /// <summary>
    /// ACC reversal proposal and approval actions. Registration makes the Accounting owner's exact
    /// names measurable and grants nothing. Both are company-wide because a journal and its reversal
    /// proposal belong to the server-resolved company and have no narrower scope dimension. They are
    /// not Critical: command-time maker-checker is enforced by the Accounting lifecycle, while this
    /// catalogue does not introduce a grant-time dual-control policy.
    /// </summary>
    public const string AccountingJournalReversePropose = "accounting.journal.reverse.propose";

    /// <inheritdoc cref="AccountingJournalReversePropose"/>
    public const string AccountingJournalReverseApprove = "accounting.journal.reverse.approve";

    /// <summary>
    /// FNS-D136 (S26.1=a, S26.2=a): the General Manager approval an accounting journal needs in addition to the Accounting
    /// Manager's when the company recorded no TL limit, or when the journal's total debit in TL is strictly above the recorded
    /// limit (<c>settings.accounting-journal-gm-approval-limit</c>). Registered, not granted: no role, seed or user receives it
    /// here (a human grant gate). Company-wide only (a journal belongs to its company). Not Critical (no user decision).
    /// </summary>
    public const string AccountingJournalGmApprove = "accounting.journal.gm-approve";

    /// <summary>
    /// Registers the Accounting owner's approved source-catalog preparation and activation names.
    /// Registration grants neither permission to a role nor approval of any uploaded catalog. Both
    /// are company-wide; the lifecycle performs its own fresh authority fences and immutable audit.
    /// </summary>
    public const string AccountingApprovedSourceCatalogPrepare = "accounting.approved-source-catalog.prepare";

    /// <inheritdoc cref="AccountingApprovedSourceCatalogPrepare"/>
    public const string AccountingApprovedSourceCatalogActivate = "accounting.approved-source-catalog.activate";

    /// <summary>
    /// B-04a (Sinan, #66 6707619685): the Accounting owner's posting account mapping catalog names (read, prepare,
    /// activate). Registered, not granted: which persona reads, prepares or activates the mapping is a human grant
    /// decision. Company-wide only; not Critical. Maker-checker (the activator is not the preparer) is enforced by
    /// the Accounting lifecycle and a database check, not by this catalogue.
    /// </summary>
    public const string AccountingPostingMappingsRead = "accounting.posting-mappings.read";

    /// <inheritdoc cref="AccountingPostingMappingsRead"/>
    public const string AccountingPostingMappingsPrepare = "accounting.posting-mappings.prepare";

    /// <inheritdoc cref="AccountingPostingMappingsRead"/>
    public const string AccountingPostingMappingsActivate = "accounting.posting-mappings.activate";

    /// <summary>ROL-D26 / ALS-D132: narrow unposted fiscal-purpose quantity classification. Registered, not granted;
    /// company-wide only, not Critical. Does not grant posting, mapping publication or stock valuation.</summary>
    public const string AccountingFiscalClassificationsManage = "accounting.fiscal-classifications.manage";

    /// <summary>
    /// FIN-S16 (M-05 Hesap Planı, KALAN_MODULLER_HAZIRLIK_PLANI_v1 M-05): the Accounting owner's narrow read of the
    /// active approved account plan (code and name of each account). Its own name per #66 5738113623 §4 ("each read
    /// is its own narrow name"). Registered, not granted: which persona reads the account plan is a human grant
    /// decision. Company-wide only; not Critical.
    /// </summary>
    public const string AccountingAccountPlanRead = "accounting.account-plan.read";

    /// <summary>
    /// İP-08 / M1 (P33-10, P20-10; YOL-D64, FNS-D139): the Accounting owner's read of the ledger ↔ sub-ledger
    /// reconciliation report and of the company's control-account rows. Registered, not granted: which persona reads the
    /// reconciliation is a human grant decision (NEEDS-SINAN). Company-wide only; not Critical. The report shows the ledger
    /// balance of every mapped control account (a part of the trial balance) without <c>accounting.journals.read</c>, so a
    /// grant of this name opens those amounts too (#1476 review P3; for the ROL-D30 grant package).
    /// </summary>
    public const string AccountingSubledgerReconciliationRead = "accounting.subledger-reconciliation.read";

    /// <summary>
    /// İP-08 / M1: preparing a control-account row (account → sub-ledger kind) and requesting it active/passive (the maker,
    /// FNS-D140). Registered, not granted (NEEDS-SINAN: who edits the table). Company-wide only; not Critical. It posts
    /// nothing and stops nothing; a prepared change is effective only after <see cref="AccountingSubledgerReconciliationApprove"/>.
    /// </summary>
    public const string AccountingSubledgerReconciliationManage = "accounting.subledger-reconciliation.manage";

    /// <summary>
    /// İP-08 / M1 (FNS-D140): approving a prepared control-account change (the
    /// checker; e.g. the financial advisor). The preparer of a change can never approve it. Registered, not granted (who
    /// approves is a human grant decision). Company-wide only; not Critical.
    /// </summary>
    public const string AccountingSubledgerReconciliationApprove = "accounting.subledger-reconciliation.approve";

    /// <summary>
    /// SAT-D65/D68/D69/D70 (Sinan, 2026-10-27, <c>SINAN_KARARLARI_2026-10-27_SATIS_EK11.md</c>): ONE separate name for editing
    /// the Sales discount limit groups, their limits (fixed, or linked group + extra points) and the person → limit group
    /// bindings, and for reading them — the Settings owner's name (<c>SettingsPermissionManifestV1.SalesDiscountLimitsManage</c>).
    /// Registered, not granted: no role, seed or user receives it here; giving it to the board members and the Admin persona
    /// is a human grant gate (SAT-D65, SAT-D69). Company-wide only. NOT Critical (SAT-D69).
    /// </summary>
    public const string SettingsSalesDiscountLimitsManage = "settings.sales-discount-limits.manage";

    /// <summary>
    /// SAT-D83 (Sinan, 2026-10-28, <c>SINAN_KARARLARI_2026-10-28_SATIS_EK12.md</c>): ONE name for reading and editing the Settings
    /// tax master — the default tax per item type (SAT-D139), the UBL-TR exemption / withholding code lists and the VUK 232
    /// withholding threshold (<c>SettingsTaxMasterPermissionManifestV1.TaxMasterManage</c>).
    /// The Muhasebe/Finans and Admin personas are the intended holders; registered, not granted: no role, seed or user receives
    /// it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsTaxMasterManage = "settings.tax-master.manage";

    /// <summary>
    /// F-029 S4b (URUN_F029 spec §5.4(1); URN-D2…D5): read the Sales delivery tolerance (SAT-D5) timeline, transfer its reviewed
    /// compiled baseline once and record new versions (<c>SettingsSalesPolicyPermissionManifestV1.DeliveryToleranceManage</c>).
    /// Registered, not granted: no role, seed or user receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsSalesDeliveryTolerancesManage = "settings.sales-delivery-tolerances.manage";

    /// <summary>
    /// F-029 S4b (URUN_F029 spec §5.4(1); URN-D2…D5): read the Sales order-approval amount thresholds (SAT-D6), transfer their
    /// reviewed compiled baseline once and record new versions per currency
    /// (<c>SettingsSalesPolicyPermissionManifestV1.ApprovalThresholdManage</c>). Registered, not granted: no role, seed or user
    /// receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsSalesApprovalThresholdsManage = "settings.sales-approval-thresholds.manage";

    /// <summary>
    /// F-029 S5 (URUN_F029 spec §5.4(2); URN-D2…D5): read the Sales quote policies — the closed loss reason list (SAT-D25)
    /// and the default quote validity (SAT-D39) — transfer their reviewed compiled baseline once and record new versions
    /// (<c>SettingsSalesQuoteAndEInvoicePolicyPermissionManifestV1.SalesQuotePolicyManage</c>). Registered, not granted: no
    /// role, seed or user receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsSalesQuotePoliciesManage = "settings.sales-quote-policies.manage";

    /// <summary>ALS-D8/D15/D63: explicit company invoice-variance policy publication. Registered only; no grant or new Critical class.</summary>
    public const string SettingsPurchaseInvoiceVariancePoliciesManage = "settings.purchase-invoice-variance-policies.manage";

    /// <summary>AG-177 (ALS-D114): publish the overdelivery thresholds of the goods receipt. Registered, not granted. Company-wide only. Not Critical.</summary>
    public const string SettingsGoodsReceiptOverdeliveryPoliciesManage = "settings.goods-receipt-overdelivery-policies.manage";

    /// <summary>SAT-D344 (AG-058-19): publish the sales weighing-difference rate. Registered, not granted. Company-wide only. Not Critical.</summary>
    public const string SettingsWeighingDifferencePoliciesManage = "settings.weighing-difference-policies.manage";

    /// <summary>AG-031 (ALS-D136, ALS-D140): publish the purchase order line approval rule. Registered, not granted. Company-wide only. Not Critical.</summary>
    public const string SettingsPurchaseOrderLineApprovalPoliciesManage = "settings.purchase-order-line-approval-policies.manage";

    public const string SettingsWarehouseTransferScaleManage = "settings.warehouse-transfer-scale.manage";

    /// <summary>
    /// F-029 S6 (URUN_F029 spec §5.4(2); URN-D2…D5): read the e-Fatura scenario policy — the scenario code list (SAT-D120)
    /// and the default scenario (SAT-D102) — transfer its reviewed compiled baseline once and record new versions
    /// (<c>SettingsSalesQuoteAndEInvoicePolicyPermissionManifestV1.EInvoiceScenarioManage</c>). Registered, not granted: no
    /// role, seed or user receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsEInvoiceScenariosManage = "settings.einvoice-scenarios.manage";

    /// <summary>
    /// F-004 (BS-9/BS-13/BS-16/BS-17; URN-D7…D9): read the company's unit conversion policy timeline — the steel density, the
    /// coefficient and document total decimals and rounding, the whole-unit rounding and the weighbridge tolerance with its
    /// boundary and base — and record new versions (<c>SettingsUnitConversionPolicyPermissionManifestV1.Manage</c>).
    /// Registered, not granted: no role, seed or user receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsUnitConversionPoliciesManage = "settings.unit-conversion-policies.manage";

    /// <summary>
    /// F-029 S1/S2 (URUN_F029 spec §5.4(4); URN-D2…D5): read the company's unit profile timeline (which unit the company may
    /// use, from when, at what quantity scale), transfer the approved baseline once and record new versions
    /// (<c>SettingsUnitProfilePermissionManifestV1.Manage</c>). Registered, not granted: no role, seed or user receives it here
    /// (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsUnitProfilesManage = "settings.unit-profiles.manage";

    /// <summary>URN-D2/D3 and KIM-D9: money profile administration; registration only, no grant.</summary>
    public const string SettingsMoneyProfilesManage = "settings.money-profiles.manage";

    /// <summary>
    /// KIM-D34: read the group-wide login attempt limit timeline (attempts per window, window length, what a window counts per)
    /// and record new versions (<c>SettingsLoginRateLimitPermissionManifestV1.Manage</c>). Registered, not granted: no role,
    /// seed or user receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsLoginRateLimitManage = "settings.login-rate-limit.manage";

    /// <summary>
    /// URT-D89: read the company's work center capacity timelines (input kg/hour and the optional due-date safety buffer in
    /// hours or days) and record new versions (<c>SettingsWorkCenterCapacityPermissionManifestV1.Manage</c>). Persona: the
    /// production manager (a persona note only). Registered, not granted: no role, seed or user receives it here (a human
    /// grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsWorkCenterCapacitiesManage = "settings.work-center-capacities.manage";

    /// <summary>
    /// FNS-D52: read the company's per-bank CSV column mappings of the bank statement import (XLSX and MT940 need none) and
    /// record new versions (<c>SettingsBankCsvMappingPermissionManifestV1.Manage</c>). Registered, not granted: no role, seed
    /// or user receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsBankCsvMappingsManage = "settings.bank-csv-mappings.manage";

    /// <summary>
    /// F-024 (NS-01): read the company's segregation of duties setting — whether the person who prepared a document may also
    /// approve it (default: no; a company run by one person may relax it) — and record new versions
    /// (<c>SettingsSegregationOfDutiesPolicyPermissionManifestV1.Manage</c>). Registered, not granted: no role, seed or user
    /// receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsSegregationOfDutiesManage = "settings.segregation-of-duties.manage";

    /// <summary>
    /// KIM-S19 (B-13): read the company's Finance opening-balance period and record open/close versions
    /// (<c>SettingsCompanyPolicyPermissionManifestV1.FinanceOpeningPeriodManage</c>). Registered, not granted: no role, seed or
    /// user receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    // FNS-D70/FNS-D68/KLN-D109: registration only, human grant gate.
    // SAT-D358/KLN-D109: separate setting, registered only; no persona is hardcoded or granted.
    public const string SettingsSalesContractDiscountLimitManage = "settings.sales-contract-discount-limit.manage";

    /// <summary>
    /// FNS-D136 (S26a): read the company's accounting journal General Manager approval limit (TL) and record new versions
    /// (<c>SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage</c>). Registered, not granted: no role, seed or user
    /// receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsAccountingJournalGmApprovalLimitManage = "settings.accounting-journal-gm-approval-limit.manage";

    public const string SettingsCollateralTypesManage = "settings.collateral-types.manage";

    public const string SettingsFinanceOpeningPeriodManage = "settings.finance-opening-period.manage";
    /// <summary>SAT-D305 technical registry name only; real authorized manager grants remain human-owned.</summary>
    public const string SettingsManufacturingScrapCostManage = "settings.manufacturing-scrap-cost.manage";
    /// <summary>KLN-D114/D115: register notification passivation duration management, no grant or deletion authority.</summary>
    public const string SettingsNotificationRetentionManage = "settings.notification-retention.manage";
    /// <summary>
    /// İP-15 3b-1 (S28.2): records the employee advance policy (currency, amount limit, open days). Registered only;
    /// company-wide, not Critical, granted to no role (human gate).
    /// </summary>
    public const string SettingsEmployeeAdvancePolicyManage = "settings.employee-advance-policy.manage";
    /// <summary>
    /// YOL-D17/YOL-D18 (W1-A): records the hour-scale and business-day approval duration class lengths. Registered, not
    /// granted; company-wide only; not Critical.
    /// </summary>
    public const string SettingsWorkApprovalDurationManage = "settings.work-approval-duration.manage";
    /// <summary>
    /// WP-A1 (AI-D24, AI-D30; DALGA_PLANI_v2 A.1): reads and records the versioned AI gateway policy (task kind × data class
    /// model table, monthly usage ceiling, per-feature switches). Registered, not granted; company-wide only; not Critical.
    /// The budget value and the grant are human gates.
    /// </summary>
    public const string SettingsAiGatewayManage = "settings.ai-gateway.manage";
    /// <summary>
    /// WP15 (DALGA_PLANI_v2 1.16, YOL-D4 (c)): reads and records the company's legal deadline calendar versions. Registered, not
    /// granted; company-wide only; not Critical.
    /// </summary>
    public const string SettingsLegalDeadlineCalendarManage = "settings.legal-deadline-calendar.manage";
    /// <summary>
    /// WP15 (1.16): sees the upcoming legal deadline counters in the Work view. Registered, not granted; company-wide only; not
    /// Critical.
    /// </summary>
    public const string SettingsLegalDeadlinesRead = "settings.legal-deadlines.read";
    public const string SettingsDocumentNumberSeriesManage = "settings.document-number-series.manage";

    /// <summary>
    /// KIM-S18 (KIM-D49/KIM-D51, API-98): read the company's purchasing reference lists (expense type, service type) and add,
    /// rename, deactivate or reactivate their entries (<c>SettingsReferenceListPermissionManifestV1.PurchasingListsManage</c>).
    /// The decided personas (KIM-D51: purchasing manager and administrator) are a persona note only. Registered, not granted:
    /// no role, seed or user receives it here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsReferenceListsManage = "settings.reference-lists.manage";

    /// <summary>
    /// KIM-S18 (B-14, URT-D8): read the company's production reference lists (paint color, scrap kind) and add, rename,
    /// deactivate or reactivate their entries (<c>SettingsReferenceListPermissionManifestV1.ProductionListsManage</c>). Who edits
    /// these lists is not decided (NEEDS-SINAN). Registered, not granted: no role, seed or user receives it here. Company-wide
    /// only. Not Critical.
    /// </summary>
    public const string SettingsProductionReferenceListsManage = "settings.production-reference-lists.manage";

    /// <summary>
    /// İP-15 / FNS-D145 (YOL-D72): read the company's two-level cost centers (department → line/plant) and add, rename,
    /// deactivate or reactivate them (<c>SettingsCostCenterPermissionManifestV1.Manage</c>). Who holds it is not decided
    /// (NEEDS-SINAN). Registered, not granted: no role, seed or user receives it here (a human grant gate). Company-wide only.
    /// Not Critical.
    /// </summary>
    public const string SettingsCostCentersManage = "settings.cost-centers.manage";

    /// <summary>
    /// İP-15 / FNS-D152 (YOL-D72): read the company's fixed asset class list and add, rename, deactivate or reactivate its
    /// entries (<c>SettingsReferenceListPermissionManifestV1.FixedAssetClassesManage</c>). Who edits it is not decided
    /// (NEEDS-SINAN). Registered, not granted: no role, seed or user receives it here. Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsFixedAssetClassesManage = "settings.fixed-asset-classes.manage";

    /// <summary>
    /// İP-15 / FNS-D146, FNS-D153 (YOL-D72): read the company's fixed asset cards, open a card and record a new version of it
    /// (<c>OrganizationFixedAssetPermissionManifestV1.Manage</c>). Who holds it is not decided (human grant gate).
    /// Registered, not granted: no role, seed or user receives it here. Company-wide only. Not Critical.
    /// </summary>
    public const string OrganizationFixedAssetsManage = "organization.fixed-assets.manage";

    /// <summary>
    /// İP-15 / FNS-D142: read the company's minimal employee list and add, rename, link, deactivate
    /// or reactivate an employee (<c>OrganizationEmployeePermissionManifestV1.Manage</c>). Registered, not granted: no role,
    /// seed or user receives it here (human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string OrganizationEmployeesManage = "organization.employees.manage";

    /// <summary>
    /// DEC-FIN-010 / KUR_GUNU / EK24 SAT-D169…D172: the Settings exchange-rate record's names
    /// (<c>SettingsExchangeRatePermissionManifestV1</c>): read the record and a rate-day resolution, correct a rate with a reason
    /// (SAT-D169; EK28 SAT-D188 intended holders: Muhasebe, Muhasebe Müdürü, Genel Müdür, Admin), and run the import from the
    /// configured official sources (disabled by default; enabling the outbound connection is a human gate). Registered, not
    /// granted: no role, seed or user receives them here. Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsExchangeRatesRead = "settings.exchange-rates.read";

    /// <inheritdoc cref="SettingsExchangeRatesRead"/>
    public const string SettingsExchangeRatesCorrect = "settings.exchange-rates.correct";

    /// <inheritdoc cref="SettingsExchangeRatesRead"/>
    public const string SettingsExchangeRatesImport = "settings.exchange-rates.import";

    /// <summary>
    /// EK31 SAT-D198: mark a day full or half day with a reason when the automatic official source left it undetermined
    /// (<c>SettingsExchangeRatePermissionManifestV1.MarkHalfDay</c>). Intended holders: Muhasebe, Muhasebe Müdürü, Genel Müdür,
    /// Admin. Registered, not granted: no role, seed or user receives it here. Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsExchangeRatesHalfDayMark = "settings.exchange-rates.half-day.mark";

    /// <summary>
    /// The independent second approval of a manually entered or changed exchange rate
    /// (<c>SettingsExchangeRatePermissionManifestV1.Approve</c>). The name alone approves nothing: the caller must also be the person the
    /// published approval duties require for that rate. Registered, not granted. Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsExchangeRatesApprove = "settings.exchange-rates.approve";

    /// <summary>
    /// Read and publish who holds the exchange-rate approval duties
    /// (<c>SettingsExchangeRatePermissionManifestV1.ApprovalDutiesManage</c>). Registered, not granted. Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsExchangeRatesApprovalDutiesManage = "settings.exchange-rates.approval-duties.manage";

    /// <summary>
    /// Start the first setup or the recovery of the exchange-rate approval duties (FNS-D298,
    /// <c>SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupStart</c>). Registered, not granted. Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsExchangeRatesApprovalDutiesSetupStart = "settings.exchange-rates.approval-duties.setup-start";

    /// <summary>
    /// Decide a started first setup or recovery of the exchange-rate approval duties, never one's own (FNS-D298,
    /// <c>SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupApprove</c>). Registered, not granted. Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsExchangeRatesApprovalDutiesSetupApprove = "settings.exchange-rates.approval-duties.setup-approve";

    /// <summary>
    /// Üretim U1-a API-01 (URT-D9/D10, <c>SINAN_KARARLARI_2026-11-01_URETIM.md</c>): the Settings owner's names for the versioned
    /// Manufacturing parameter profiles (<c>ManufacturingParameterProfileActionsV1</c>) — read, prepare, approve, publish. The
    /// lifecycle enforces approver ≠ preparer and publisher ≠ preparer at command time (D-MFG-PROFILE-AUTH-01=A). Registered,
    /// not granted: no role, seed or user receives them here (a human grant gate). Company-wide only. Not Critical.
    /// </summary>
    public const string SettingsManufacturingParameterProfilesRead = "settings.manufacturing-parameter-profiles.read";

    /// <summary>
    /// 2026-10-21 No133 / K16: generic policy names are registered, not granted. Company-wide only.
    /// URN-D3/D4 govern the actual family lifecycle; registering approve does not add an approval step.
    /// The publish-critical name is an additional authority name, not a new Critical classification.
    /// </summary>
    public const string SettingsPoliciesPrepare = "settings.policies.prepare";

    /// <inheritdoc cref="SettingsPoliciesPrepare"/>
    public const string SettingsPoliciesApprove = "settings.policies.approve";

    /// <inheritdoc cref="SettingsPoliciesPrepare"/>
    public const string SettingsPoliciesPublish = "settings.policies.publish";

    /// <inheritdoc cref="SettingsPoliciesPrepare"/>
    public const string SettingsPoliciesPublishCritical = "settings.policies.publish-critical";

    /// <inheritdoc cref="SettingsManufacturingParameterProfilesRead"/>
    public const string SettingsManufacturingParameterProfilesPrepare = "settings.manufacturing-parameter-profiles.prepare";

    /// <inheritdoc cref="SettingsManufacturingParameterProfilesRead"/>
    public const string SettingsManufacturingParameterProfilesApprove = "settings.manufacturing-parameter-profiles.approve";

    /// <inheritdoc cref="SettingsManufacturingParameterProfilesRead"/>
    public const string SettingsManufacturingParameterProfilesPublish = "settings.manufacturing-parameter-profiles.publish";

    /// <summary>
    /// Üretim U1-a API-02 (URT-D6/D7): the Settings owner's names for the Manufacturing tolerance registry write path — read
    /// (<c>ManufacturingToleranceProfileReadActionV1</c>) and the lifecycle names declared in
    /// <c>ManufacturingToleranceProfileActionsV1</c>. Registered, not granted (a human grant gate). Company-wide only. Not
    /// Critical: maker ≠ approver is the lifecycle's command-time rule.
    /// </summary>
    public const string SettingsManufacturingToleranceProfilesRead = "settings.manufacturing-tolerance-profiles.read";

    /// <inheritdoc cref="SettingsManufacturingToleranceProfilesRead"/>
    public const string SettingsManufacturingToleranceProfilesPrepare = "settings.manufacturing-tolerance-profiles.prepare";

    /// <inheritdoc cref="SettingsManufacturingToleranceProfilesRead"/>
    public const string SettingsManufacturingToleranceProfilesApprove = "settings.manufacturing-tolerance-profiles.approve";

    /// <inheritdoc cref="SettingsManufacturingToleranceProfilesRead"/>
    public const string SettingsManufacturingToleranceProfilesPublish = "settings.manufacturing-tolerance-profiles.publish";

    /// <summary>
    /// ERP-000G / AT-065 (document vault core): the vault owner's names (DocumentsPermissionManifestV1). Read lists an
    /// owner record's documents and downloads a clean version; upload stores a new document on an owner record. Both
    /// are measured ON TOP of the owner record's own read (the Cari party: counterparty.parties.read), so a document is
    /// never more visible than its record. Registered, not granted: no role, seed or user receives them here; the only
    /// grants are the disposable c02 browser actors. Company-wide only: a document is a company record. Not Critical.
    /// </summary>
    public const string DocumentsFilesRead = "documents.files.read";

    /// <inheritdoc cref="DocumentsFilesRead"/>
    public const string DocumentsFilesUpload = "documents.files.upload";

    /// <summary>
    /// B-26 (DEC-DOC-002): link an EXISTING document to one more owner record without a second upload. Measured ON TOP
    /// of the owner's read of BOTH records (the document's and the new one's). Registered, not granted: no role, seed or
    /// user receives it here (a grant is a human gate). Company-wide only. Not Critical.
    /// </summary>
    public const string DocumentsFilesLink = "documents.files.link";

    /// <summary>STK-S29 / KLN-D33/D73/D109: company branding and separate module template duties. Registered only; no grant or Critical classification.</summary>
    public const string DocumentsCompanyBrandingManage = "documents.company-branding.manage";
    public const string DocumentsSalesTemplatePrepare = "documents.templates.sales.prepare";
    public const string DocumentsSalesTemplatePublish = "documents.templates.sales.publish";
    public const string DocumentsInventoryTemplatePrepare = "documents.templates.inventory.prepare";
    public const string DocumentsInventoryTemplatePublish = "documents.templates.inventory.publish";
    public const string DocumentsLogisticsTemplatePrepare = "documents.templates.logistics.prepare";
    public const string DocumentsLogisticsTemplatePublish = "documents.templates.logistics.publish";

    public const string IdentityProfileRead = "identity.profile.read";
    public const string IdentityAccessRequest = "identity.access.request";
    public const string IdentityAccessApprove = "identity.access.approve";
    public const string IdentityRolesManage = "identity.roles.manage";
    public const string IdentityAuditRead = "identity.audit.read";
    /// <summary>
    /// SY-01/SY-02 read-only access view: who holds which role, permission and scope in the company. Critical and
    /// company-wide only (user decision 2026-09-28); no seeded role holds it.
    /// </summary>
    public const string IdentityAssignmentsRead = "identity.assignments.read";
    /// <summary>
    /// KIM-D9 (user decision 2026-11-12): manage local user accounts (create, deactivate, reset a password) in the
    /// company. Registered, not granted: no role, seed or user receives it here (a grant is a human gate). Company-wide
    /// only. Not Critical: the account itself carries no permission; what it may do is decided by role assignment,
    /// which stays under identity.roles.manage and identity.access.approve.
    /// </summary>
    public const string IdentityUsersManage = "identity.users.manage";
    /// <summary>
    /// ADR-SEC-001 section 5 read of the company's security event channel (security.SecurityEvents). Company-wide
    /// only; platform rows need a separate platform permission. Critical (user decision 2026-11-11, Issue #66
    /// comment 6810051185 item 19: held only by Sinan and the admin; any other holder needs Sinan's approval). No
    /// seeded role holds it: applying the grant is a human gate.
    /// </summary>
    public const string PlatformSecurityEventsRead = "platform.security-events.read";
    /// <summary>
    /// AI-3 right-panel capability: may ask the READ-only AI runtime in the company context. AI-D8 keeps the name and
    /// makes it company-wide (registered company-wide only, not critical). The decided starting holders are the admin
    /// and general-manager personas, but no seeded role holds it: applying that grant is a human gate. Each owner READ
    /// tool still requires its own permissions in addition to this capability, and the runtime itself stays off (AI-D6).
    /// </summary>
    public const string AiPanelUse = "ai.panel.use";
    /// <summary>
    /// W1-C (AI-D20/AI-D23, YOL-D19; DALGA_PLANI_v2 1.7): write a note on a record the actor can read (the record's owner
    /// answers the read) and passivate one's own note. A note is never edited or deleted. Company-wide only (Work filters by no
    /// site, location or work center). Not Critical. Registered, not granted: no seeded role holds it; a grant is a human gate.
    /// </summary>
    public const string WorkNotesWrite = "work.notes.write";
    /// <summary>
    /// W1-C: create a task (bound to a readable record or free-standing) for an active member of the same company, and cancel a
    /// task one assigned. Company-wide only. Not Critical. Registered, not granted (a grant is a human gate).
    /// </summary>
    public const string WorkTasksAssign = "work.tasks.assign";
    /// <summary>
    /// W1-C: complete a task assigned to oneself (only the assignee may; that rule lives in the Work domain, not here).
    /// Company-wide only. Not Critical. Registered, not granted (a grant is a human gate).
    /// </summary>
    public const string WorkTasksComplete = "work.tasks.complete";
    /// <summary>
    /// WP-C6 (AI-D30; DALGA_PLANI_v2 C.6): view another person's personal assistant memory in the company and close one of
    /// their entries or their whole memory. Every view and closure is audited and, per AI-D39, not notified to the person.
    /// It never lets the holder edit or read the text of an entry its owner deleted. Separate from every other permission as
    /// AI-D30 requires. Company-wide only. Not Critical. Registered, not granted: no seeded role holds it; a grant is a human gate.
    /// </summary>
    public const string WorkAssistantMemoryOversee = "work.assistant-memory.oversee";
    /// <summary>
    /// WP2 (YOL-D28, YOL-D17): "onay yükseltme". A holder receives in the Work inbox the approvals whose duration ran out after
    /// the one reminder (the approval rule table's escalation permission names this one by default), and sees the "sahipsiz
    /// onay" view (no eligible approver). It decides nothing: the decision is still the owner's command under the owner's
    /// approver permission. Company-wide only. Not Critical. Registered, not granted: no seeded role holds it; while no one
    /// holds it only the approvers get the reminder (YOL-D28). A grant is a human gate.
    /// </summary>
    public const string WorkApprovalsEscalate = "work.approvals.escalate";
    /// <summary>ROL-D27: manages the company's approval delegations; never grants an approval permission.
    /// Company-wide only. Registered, not granted; Critical classification and assignments remain human gates.</summary>
    public const string WorkDelegationsManage = "work.delegations.manage";
    /// <summary>
    /// AG-064: lists the outbox deliveries that ran out of attempts and gives ONE of them one more attempt (expected version,
    /// reason, audit). It moves no cursor and shows no event content. Company-wide only. Not Critical. Registered, not granted: no
    /// seeded role holds it; a grant is a human gate.
    /// </summary>
    public const string WorkOutboxRequeue = "work.outbox.requeue";
    /// <summary>
    /// Y-A1 (AI-D12, AI-D32, DALGA_PLANI_v2 A.4 (1)): may use the READ tool <c>decisions.lookup.v1</c> over the decision
    /// index in addition to <see cref="AiPanelUse"/>. AI-D36 recommends it for every user role (consistent with ROL-D16);
    /// registered company-wide only, not critical, and no seeded role holds it: applying the grant is a human gate.
    /// </summary>
    public const string AiDecisionsRead = "ai.decisions.read";
    /// <summary>
    /// WP-B3 (AI-D22 "belgeden taslak", AI-D34 c, DALGA_PLANI_v2 B.3): may turn an e-mail, PDF, pasted text or structured
    /// file into a sales order, supplier confirmation or incoming invoice DRAFT, in addition to <see cref="AiPanelUse"/> and
    /// the owner module's own permission for that kind. A draft creates no record. Company-wide only, not critical.
    /// Registered, not granted: no seeded role holds it; a grant is a human gate.
    /// </summary>
    public const string AiDocumentDraftsPrepare = "ai.document-drafts.prepare";
    /// <summary>
    /// WP-B3, AI-D41 ("belgeden taslak teyidi"): may turn a supplier's confirmation document into a supplier confirmation
    /// DRAFT, in addition to <see cref="AiPanelUse"/> and <see cref="AiDocumentDraftsPrepare"/>. Replaces
    /// ASSUMPTION-AI-DRAFT-CONFIRMATION-1. A draft creates no record. Company-wide only, not critical. Registered, not
    /// granted: no seeded role holds it; a grant is a human gate.
    /// </summary>
    public const string AiDocumentDraftsSupplierConfirmation = "ai.document-drafts.supplier-confirmation";
    /// <summary>
    /// WP14 (DALGA_PLANI_v2 1.15, DEC-DOC-009): download a report-centre page as CSV/XLSX. The report's own owner read permissions
    /// are required as well; every export writes an append-only export record and an audit event. Company-wide only. Not Critical
    /// (a Critical marking is a human decision). Registered, not granted: no seeded role holds it; a grant is a human gate.
    /// </summary>
    public const string ReportingExport = "reporting.export";
    /// <summary>
    /// WP14 (YOL-D13, ROL-D13): build the company's auditor package (read-only export of the sections the actor can read; the
    /// auditor gets no system access). Company-wide only. Not Critical. Registered, not granted (a grant is a human gate).
    /// </summary>
    public const string ReportingAuditorPackageExport = "reporting.auditor-package.export";
    /// <summary>
    /// WP14 (ROL-D15, YOL-D6): read the intercompany transaction dump. ROL-D15 recommends the general manager, the system
    /// administrator and the accounting manager; registered, not granted: applying that grant is a human gate. Company-wide only.
    /// Not Critical.
    /// </summary>
    public const string ReportingIntercompanyRead = "reporting.intercompany.read";
    /// <summary>
    /// WP14 (YOL-D31): link a party card to the Göymen group company it is, or clear the link (the intercompany report's only
    /// definition of a group company; never a tax-number match). Group-wide field, changed from the active company with an audit
    /// event. Company-wide only. Not Critical. Registered, not granted: no seeded role holds it; a grant is a human gate.
    /// </summary>
    public const string CounterpartyPartiesGroupCompanyLinkUpdate = "counterparty.parties.group-company-link.update";
    /// <summary>
    /// WP-A4 (AI-D32 "onaylı karar dizini", DALGA_PLANI_v2 A.4): approve (or withdraw the approval of) one published AI
    /// knowledge package version (the decision index or the release behaviour knowledge) for the company; until an
    /// approval of the exact packaged bytes exists, the reading tools answer unavailable. Company-wide only. Not marked
    /// Critical (marking it is a human gate). Registered, not granted: no seeded role holds it; a grant is a human gate.
    /// </summary>
    public const string AiKnowledgeApprove = "ai.knowledge.approve";

    /// <summary>AI-D55: human approval of exact record-bound email; no grant, provider activation or automatic send.</summary>
    public const string AiEmailSend = "ai.email.send";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(
        [
            OrganizationCompaniesOpen,
            IdentityCompanyFirstAdminAssign,
            OrganizationContextRead,
            OrganizationSitesRead,
            OrganizationLocationsRead,
            OrganizationWorkCentersRead,
            OrganizationLocationsStatusUpdate,
            OrganizationSitesWrite,
            OrganizationLocationsWrite,
            OrganizationWorkCentersWrite,
            OrganizationWorkCenterCalendarsWrite,
            OrganizationCompanyTaxIdRequest,
            OrganizationCompanyTaxIdApprove,
            CounterpartyPartiesRead,
            CounterpartyPartiesExport,
            CounterpartyPartiesCreate,
            CounterpartyPartiesActivate,
            CounterpartyPartiesUpdateBasic,
            CounterpartyAccountsCreate,
            CounterpartyAccountsStatusUpdate,
            CounterpartyPartiesTaxIdentityUpdate,
            CounterpartyPartiesTaxIdentityApprove,
            CounterpartyCustomerGroupsManage,
            CounterpartyAccountsCustomerGroupAssign,
            CounterpartyAccountsResponsibleAssign,
            CounterpartyAccountsEDocumentUpdate,
            CounterpartiesLegalNamePropose,
            CounterpartiesLegalNameApprove,
            CounterpartyPartiesMergeApprove,
            CounterpartyPartiesSuccessionRecord,
            CounterpartyPartiesGroupDeactivate,
            CounterpartyPartyIbansRead,
            CounterpartyPartyIbansManage,
            CounterpartyPartyIbansApprove,
            CounterpartyOpeningBatchesApprove,
            CounterpartyAccountsIntegrationCodeUpdate,
            ProductOperationalSelectionRead,
            ProductPriceListsRead,
            ProductPriceListsWrite,
            ProductPriceListsPublish,
            ProductItemTypeManage,
            ProductDimensionManage,
            ProductProfileWeightsImport,
            ProductPackageStandardsManage,
            ProductPaintMembershipsManage,
            ProductCogsClassificationsManage,
            ProductPackageStandardsApprove,
            SalesDraftsCreate,
            SalesDraftsRead,
            SalesOrdersApprove,
            SalesOrdersPriceWrite,
            SalesOrdersPriceRead,
            SalesOrdersMarginRead,
            SalesOrdersPriceFloorExceptionApprove,
            SalesOrdersDiscountExceptionApprove,
            SalesOrdersDeliveryScheduleWrite,
            SalesOrdersCancel,
            SalesOrdersForceClose,
            SalesOrdersClose,
            SalesOrdersOverDeliveryApprove,
            SalesOrdersRiskExceptionRequest,
            SalesOrdersRiskExceptionApprove,
            SalesOrdersLineClose,
            SalesOrdersSourcePlanWrite,
            SalesOrdersQuantityWrite,
            SalesOrdersHeaderWrite,
            SalesOrdersCustomerAcceptanceRecord,
            SalesRequestsWrite,
            SalesRequestsRead,
            SalesRequestsApprove,
            SalesQuotesWrite,
            SalesQuotesRead,
            SalesQuotesExpiredConversionApprove,
            SalesInvoicesRead,
            SalesInvoicesWrite,
            SalesInvoicesApprove,
            SalesInvoicesMatch,
            SalesInvoicesFinalize,
            SalesInvoicesExport,
            SalesReportsRead,
            SalesReturnsRead,
            SalesReturnsWrite,
            SalesReturnsApprove,
            SalesReturnsFinalize,
            SalesContractsRead,
            SalesContractsWrite,
            SalesContractsDiscountApprove,
            SalesContractsCommitmentIncreaseApprove,
            ManufacturingPlansWrite,
            ManufacturingPlansApprove,
            ManufacturingOrdersCreate,
            ManufacturingFactsRecord,
            ManufacturingOrdersRead,
            ManufacturingFactsCorrect,
            ManufacturingOrdersClose,
            ManufacturingOrdersCloseExceptionApprove,
            ManufacturingOrdersWrite,
            ManufacturingOrdersCancel,
            ManufacturingOrdersReopen,
            ManufacturingPlansRead,
            ManufacturingPlansCancel,
            ManufacturingPlansReorder,
            ManufacturingScrapPricesRead,
            ManufacturingScrapPricesWrite,
            ManufacturingReportsRead,
            InventoryLabelsRead,
            InventoryBalancesRead,
            InventoryOpeningStockRecord,
            InventoryPhysicalAllocationWrite,
            InventoryFutureAllocationRead,
            InventoryFutureAllocationWrite,
            InventoryLabelTransformationRecord,
            InventoryLabelClassificationWrite,
            InventoryStockCountRecord,
            InventoryStockCountApprove,
            InventoryStockScrapRecord,
            InventoryStockScrapApprove,
            InventoryStockTransferWrite,
            InventoryStockTransferCancel,
            InventoryStockTransferOverageApprove,
            InventoryStockTransferLossRecord,
            InventoryStockTransferLossApprove,
            InventoryOpeningCostSubmit,
            InventoryOpeningCostApprove,
            InventoryOpeningStockApprove,
            InventoryCustomerGoodsReceiptRecord,
            InventoryCustomerGoodsReceiptReverse,
            InventoryAverageCostRead,
            LogisticsLoadingInstructionsCreate,
            LogisticsLoadingInstructionsRead,
            LogisticsLoadsRecord,
            LogisticsShipmentsRecord,
            LogisticsShipmentPlanExcessApprove,
            LogisticsDeliveriesRecord,
            LogisticsWeighingsRecord,
            LogisticsWeighingsCorrect,
            LogisticsDispatchNotesCreate,
            LogisticsDispatchNotesApprove,
            LogisticsDispatchNotesCancel,
            LogisticsTransferOutgoingDocumentsRead,
            LogisticsTransferDeparturesRecord,
            LogisticsLoadingInstructionsCancel,
            LogisticsCustomerReturnsRead,
            LogisticsCustomerReturnsRequest,
            LogisticsCustomerReturnsDecision,
            LogisticsShipmentCancellationsRequest,
            LogisticsShipmentCancellationsDecision,
            LogisticsWeighingDifferencesRecord,
            LogisticsWeighingDifferencesApprove,
            LogisticsWeighingDifferencesRead,
            LogisticsOperationsSalesWorkRead,
            LogisticsOperationsPurchaseWorkRead,
            PurchasingOrdersCreate,
            PurchasingOrdersRead,
            PurchasingOrdersApprove,
            PurchasingGoodsReceiptsRecord,
            PurchasingUnorderedCommercialReviewDecide,
            PurchasingUnorderedServiceControlDecide,
            PurchasingRequestsApprove,
            PurchasingRequestsWithdraw,
            PurchasingOrdersCancel,
            PurchasingOrdersPriceRead,
            PurchasingOrdersRevise,
            PurchasingOrdersClose,
            PurchasingGoodsReceiptsApproveVariance,
            PurchasingGoodsReceiptsApproveOverdelivery,
            PurchasingFutureAllocationRelease,
            PurchasingSupplierReturnsRecord,
            PurchasingSupplierReturnInvoicesPrepare,
            PurchasingSupplierReturnInvoicesApprove,
            PurchasingSupplierReturnInvoicesFinalize,
            PurchasingOrderLinesApproveDepartment,
            PurchasingOrderLinesApproveInvestment,
            PurchasingInvoicesRead,
            PurchasingInvoicesImport,
            PurchasingInvoicesMatch,
            PurchasingInvoicesApproveVariance,
            PurchasingInvoicesFinalize,
            AccountingPeriodsRead,
            AccountingPeriodsPropose,
            AccountingPeriodsApprove,
            AccountingPeriodsClose,
            AccountingPeriodsReopen,
            AccountingJournalsRead,
            AccountingPostingQueuesRead,
            AccountingNormalJournalDraftCreate,
            AccountingNormalJournalDraftApprove,
            AccountingJournalReversePropose,
            AccountingJournalReverseApprove,
            AccountingJournalGmApprove,
            AccountingApprovedSourceCatalogPrepare,
            AccountingApprovedSourceCatalogActivate,
            AccountingPostingMappingsRead,
            AccountingPostingMappingsPrepare,
            AccountingPostingMappingsActivate,
            AccountingFiscalClassificationsManage,
            AccountingAccountPlanRead,
            AccountingSubledgerReconciliationRead,
            AccountingSubledgerReconciliationManage,
            AccountingSubledgerReconciliationApprove,
            FinanceBankAccountRead,
            FinanceBankAccountPropose,
            FinanceBankAccountApprove,
            FinanceCashAccountRead,
            FinanceCashAccountPropose,
            FinanceCashAccountApprove,
            FinanceCashAccountPassivationPropose,
            FinanceCashAccountPassivationApprove,
            FinanceCashAccountReactivationPropose,
            FinanceCashAccountReactivationApprove,
            FinanceCreditLimitsRead,
            FinanceCreditLimitsPropose,
            FinanceCreditLimitsApprove,
            FinanceCollateralsRead,
            FinanceCollateralsRecord,
            FinanceOpeningBalancesRead,
            FinanceOpeningBalancesPropose,
            FinanceOpeningBalancesApprove,
            FinanceCreditsRead,
            FinanceCreditsPropose,
            FinanceCreditsApprove,
            FinanceOfficialInvoiceImportUpload,
            FinanceOfficialInvoiceImportApprove,
            FinanceOfficialSalesInvoicesRecord,
            FinanceOfficialSalesInvoicesApprove,
            FinanceOfficialSalesInvoicesWithdraw,
            FinanceManualReceiptDraftSave,
            FinanceManualReceiptDraftRead,
            FinanceManualReceiptAmountRead,
        FinanceManualReceiptRecord,
        FinanceManualReceiptReversePropose,
        FinanceManualReceiptReverseApprove,
        FinanceManualReceiptApprove,
        FinanceManualBankPaymentDraftSave,
        FinanceManualBankPaymentDraftRead,
        FinanceManualBankPaymentApprove,
        FinanceManualBankPaymentRecord,
        FinanceManualBankPaymentReversePropose,
        FinanceManualBankPaymentReverseApprove,
        FinanceExpensePaymentDraftSave,
        FinanceExpensePaymentDraftRead,
        FinanceExpensePaymentApprove,
        FinanceExpensePaymentRecord,
        FinanceCashTransfersRead,
        FinanceCashTransfersCommit,
        FinanceCashTransfersApprove,
        FinanceTreasuryBalanceRead,
        FinanceCustomerInstrumentRead,
        FinanceCustomerInstrumentAmountRead,
        FinanceCustomerInstrumentReceive,
        FinanceCustomerInstrumentStatusChange,
        FinanceCustomerInstrumentCollect,
        FinanceCustomerInstrumentEndorse,
        FinanceGivenInstrumentRead,
        FinanceGivenInstrumentAmountRead,
        FinanceGivenInstrumentIssue,
        FinanceGivenInstrumentPay,
        FinanceGivenInstrumentStatusChange,
        FinancePartyLedgerRead,
        FinancePartyLedgerAmountRead,
        FinancePartyBalanceTransfersRecord,
        FinanceExpenseClaimsSubmitOwn,
        FinanceExpenseClaimsManage,
        FinanceExpenseClaimsApprove,
        FinancePartyOffsetsPropose,
        FinancePartyOffsetsApprove,
        FinanceSupplierAdvancesLink,
        FinanceSupplierAdvanceOffsetsApprove,
        FinanceDbsRead,
        FinanceDbsPropose,
        FinanceDbsApprove,
        FinanceCompanyCardsRead,
        FinanceCompanyCardsPropose,
        FinanceCompanyCardsApprove,
        FinanceCompanyCardsRecord,
        FinanceBankStatementsImport,
        FinanceBankStatementsRead,
        FinanceBankStatementsMatch,
        FinanceOpenItemsRead,
        FinanceOpenItemsAmountRead,
        FinanceAllocationWrite,
        FinanceAllocationRead,
            DocumentsFilesRead,
            DocumentsFilesUpload,
            DocumentsFilesLink,
            DocumentsCompanyBrandingManage,
            DocumentsSalesTemplatePrepare,
            DocumentsSalesTemplatePublish,
            DocumentsInventoryTemplatePrepare,
            DocumentsInventoryTemplatePublish,
            DocumentsLogisticsTemplatePrepare,
            DocumentsLogisticsTemplatePublish,
            SettingsSalesDiscountLimitsManage,
            SettingsTaxMasterManage,
            SettingsSalesDeliveryTolerancesManage,
            SettingsSalesApprovalThresholdsManage,
            SettingsSalesQuotePoliciesManage,
            SettingsPurchaseInvoiceVariancePoliciesManage,
            SettingsGoodsReceiptOverdeliveryPoliciesManage,
            SettingsWeighingDifferencePoliciesManage,
            SettingsPurchaseOrderLineApprovalPoliciesManage,
            SettingsWarehouseTransferScaleManage,
            SettingsEInvoiceScenariosManage,
            SettingsUnitConversionPoliciesManage,
            SettingsUnitProfilesManage,
            SettingsMoneyProfilesManage,
            SettingsLoginRateLimitManage,
            SettingsWorkCenterCapacitiesManage,
            SettingsBankCsvMappingsManage,
            SettingsSegregationOfDutiesManage,
            SettingsSalesContractDiscountLimitManage,
            SettingsAccountingJournalGmApprovalLimitManage,
            SettingsCollateralTypesManage,
            SettingsFinanceOpeningPeriodManage,
            SettingsManufacturingScrapCostManage,
            SettingsNotificationRetentionManage,
            SettingsEmployeeAdvancePolicyManage,
            SettingsWorkApprovalDurationManage,
            SettingsAiGatewayManage,
            SettingsLegalDeadlineCalendarManage,
            SettingsLegalDeadlinesRead,
            SettingsDocumentNumberSeriesManage,
            SettingsReferenceListsManage,
            SettingsProductionReferenceListsManage,
            SettingsCostCentersManage,
            SettingsFixedAssetClassesManage,
            OrganizationFixedAssetsManage,
            OrganizationEmployeesManage,
            SettingsExchangeRatesRead,
            SettingsExchangeRatesCorrect,
            SettingsExchangeRatesImport,
            SettingsExchangeRatesHalfDayMark,
            SettingsExchangeRatesApprove,
            SettingsExchangeRatesApprovalDutiesManage,
            SettingsExchangeRatesApprovalDutiesSetupStart,
            SettingsExchangeRatesApprovalDutiesSetupApprove,
            SettingsManufacturingParameterProfilesRead,
            SettingsPoliciesPrepare,
            SettingsPoliciesApprove,
            SettingsPoliciesPublish,
            SettingsPoliciesPublishCritical,
            SettingsManufacturingParameterProfilesPrepare,
            SettingsManufacturingParameterProfilesApprove,
            SettingsManufacturingParameterProfilesPublish,
            SettingsManufacturingToleranceProfilesRead,
            SettingsManufacturingToleranceProfilesPrepare,
            SettingsManufacturingToleranceProfilesApprove,
            SettingsManufacturingToleranceProfilesPublish,
            IdentityProfileRead,
            IdentityAccessRequest,
            IdentityAccessApprove,
            IdentityRolesManage,
            IdentityAuditRead,
            IdentityAssignmentsRead,
            AiPanelUse,
            AiDecisionsRead,
            AiDocumentDraftsPrepare,
            AiDocumentDraftsSupplierConfirmation,
            AiKnowledgeApprove,
            AiEmailSend,
            IdentityUsersManage,
            PlatformSecurityEventsRead,
            WorkNotesWrite,
            WorkTasksAssign,
            WorkTasksComplete,
            WorkAssistantMemoryOversee,
            WorkApprovalsEscalate,
            WorkDelegationsManage,
            WorkOutboxRequeue,
            ReportingExport,
            ReportingAuditorPackageExport,
            ReportingIntercompanyRead,
            CounterpartyPartiesGroupCompanyLinkUpdate,
        ],
        StringComparer.Ordinal);

    public static IReadOnlySet<string> Critical { get; } = new HashSet<string>(
        [
            OrganizationCompaniesOpen,
            IdentityAccessApprove,
            IdentityRolesManage,
            IdentityAuditRead,
            IdentityAssignmentsRead,
            PlatformSecurityEventsRead,
            FinanceBankAccountPropose,
            FinanceBankAccountApprove,
            FinanceCashAccountPropose,
            FinanceCashAccountApprove,
            FinanceCashAccountPassivationPropose,
            FinanceCashAccountPassivationApprove,
            FinanceCashAccountReactivationPropose,
            FinanceCashAccountReactivationApprove,
            FinanceCreditLimitsApprove,
            FinanceCreditsApprove,
            CounterpartyPartiesTaxIdentityApprove,
        ],
        StringComparer.Ordinal);

    public static IReadOnlySet<string> CompanyWideOnly { get; } = new HashSet<string>(
        [
            OrganizationSitesWrite,
            OrganizationCompanyTaxIdRequest,
            OrganizationCompanyTaxIdApprove,
            CounterpartyPartiesRead,
            CounterpartyPartiesExport,
            CounterpartyPartiesCreate,
            CounterpartyPartiesActivate,
            CounterpartyPartiesUpdateBasic,
            CounterpartyAccountsCreate,
            CounterpartyAccountsStatusUpdate,
            CounterpartyPartiesTaxIdentityUpdate,
            CounterpartyPartiesTaxIdentityApprove,
            CounterpartyCustomerGroupsManage,
            CounterpartyAccountsCustomerGroupAssign,
            CounterpartyAccountsResponsibleAssign,
            CounterpartyAccountsEDocumentUpdate,
            CounterpartiesLegalNamePropose,
            CounterpartiesLegalNameApprove,
            CounterpartyPartiesMergeApprove,
            CounterpartyPartiesSuccessionRecord,
            CounterpartyPartiesGroupDeactivate,
            CounterpartyPartyIbansRead,
            CounterpartyPartyIbansManage,
            CounterpartyPartyIbansApprove,
            CounterpartyOpeningBatchesApprove,
            CounterpartyAccountsIntegrationCodeUpdate,
            ProductOperationalSelectionRead,
            ProductPriceListsRead,
            ProductPriceListsWrite,
            ProductPriceListsPublish,
            ProductItemTypeManage,
            ProductDimensionManage,
            ProductProfileWeightsImport,
            ProductPackageStandardsManage,
            ProductPaintMembershipsManage,
            ProductPackageStandardsApprove,
            SalesDraftsCreate,
            SalesDraftsRead,
            SalesOrdersApprove,
            SalesOrdersPriceWrite,
            SalesOrdersPriceRead,
            SalesOrdersMarginRead,
            SalesOrdersPriceFloorExceptionApprove,
            SalesOrdersDiscountExceptionApprove,
            SalesOrdersDeliveryScheduleWrite,
            SalesOrdersCancel,
            SalesOrdersForceClose,
            SalesOrdersClose,
            SalesOrdersOverDeliveryApprove,
            SalesOrdersRiskExceptionRequest,
            SalesOrdersRiskExceptionApprove,
            SalesOrdersLineClose,
            SalesOrdersSourcePlanWrite,
            SalesOrdersQuantityWrite,
            SalesOrdersHeaderWrite,
            SalesOrdersCustomerAcceptanceRecord,
            SalesRequestsWrite,
            SalesRequestsRead,
            SalesRequestsApprove,
            SalesQuotesWrite,
            SalesQuotesRead,
            SalesQuotesExpiredConversionApprove,
            SalesInvoicesRead,
            SalesInvoicesWrite,
            SalesInvoicesApprove,
            SalesInvoicesMatch,
            SalesInvoicesFinalize,
            SalesInvoicesExport,
            SalesReportsRead,
            SalesReturnsRead,
            SalesReturnsWrite,
            SalesReturnsApprove,
            SalesReturnsFinalize,
            SalesContractsRead,
            SalesContractsWrite,
            SalesContractsDiscountApprove,
            SalesContractsCommitmentIncreaseApprove,
            ManufacturingPlansWrite,
            ManufacturingPlansApprove,
            ManufacturingOrdersCreate,
            ManufacturingFactsRecord,
            ManufacturingOrdersRead,
            ManufacturingFactsCorrect,
            ManufacturingOrdersClose,
            ManufacturingOrdersCloseExceptionApprove,
            ManufacturingOrdersWrite,
            ManufacturingOrdersCancel,
            ManufacturingOrdersReopen,
            ManufacturingPlansRead,
            ManufacturingPlansCancel,
            ManufacturingPlansReorder,
            ManufacturingScrapPricesRead,
            ManufacturingScrapPricesWrite,
            ManufacturingReportsRead,
            InventoryLabelsRead,
            InventoryBalancesRead,
            InventoryOpeningStockRecord,
            InventoryPhysicalAllocationWrite,
            InventoryFutureAllocationRead,
            InventoryFutureAllocationWrite,
            InventoryLabelTransformationRecord,
            InventoryLabelClassificationWrite,
            InventoryStockCountRecord,
            InventoryStockCountApprove,
            InventoryStockScrapRecord,
            InventoryStockScrapApprove,
            InventoryStockTransferWrite,
            InventoryStockTransferCancel,
            InventoryStockTransferOverageApprove,
            InventoryStockTransferLossRecord,
            InventoryStockTransferLossApprove,
            InventoryOpeningCostSubmit,
            InventoryOpeningCostApprove,
            InventoryOpeningStockApprove,
            InventoryCustomerGoodsReceiptRecord,
            InventoryCustomerGoodsReceiptReverse,
            InventoryAverageCostRead,
            LogisticsLoadingInstructionsCreate,
            LogisticsLoadingInstructionsRead,
            LogisticsLoadsRecord,
            LogisticsShipmentsRecord,
            LogisticsShipmentPlanExcessApprove,
            LogisticsDeliveriesRecord,
            LogisticsWeighingsRecord,
            LogisticsWeighingsCorrect,
            LogisticsDispatchNotesCreate,
            LogisticsDispatchNotesApprove,
            LogisticsDispatchNotesCancel,
            LogisticsTransferOutgoingDocumentsRead,
            LogisticsTransferDeparturesRecord,
            LogisticsLoadingInstructionsCancel,
            LogisticsCustomerReturnsRead,
            LogisticsCustomerReturnsRequest,
            LogisticsCustomerReturnsDecision,
            LogisticsShipmentCancellationsRequest,
            LogisticsShipmentCancellationsDecision,
            LogisticsWeighingDifferencesRecord,
            LogisticsWeighingDifferencesApprove,
            LogisticsWeighingDifferencesRead,
            LogisticsOperationsSalesWorkRead,
            LogisticsOperationsPurchaseWorkRead,
            PurchasingOrdersCreate,
            PurchasingOrdersRead,
            PurchasingOrdersApprove,
            PurchasingGoodsReceiptsRecord,
            PurchasingUnorderedCommercialReviewDecide,
            PurchasingUnorderedServiceControlDecide,
            PurchasingRequestsApprove,
            PurchasingRequestsWithdraw,
            PurchasingOrdersCancel,
            PurchasingOrdersPriceRead,
            PurchasingOrdersRevise,
            PurchasingOrdersClose,
            PurchasingGoodsReceiptsApproveVariance,
            PurchasingGoodsReceiptsApproveOverdelivery,
            PurchasingFutureAllocationRelease,
            PurchasingSupplierReturnsRecord,
            PurchasingSupplierReturnInvoicesPrepare,
            PurchasingSupplierReturnInvoicesApprove,
            PurchasingSupplierReturnInvoicesFinalize,
            PurchasingOrderLinesApproveDepartment,
            PurchasingOrderLinesApproveInvestment,
            PurchasingInvoicesRead,
            PurchasingInvoicesImport,
            PurchasingInvoicesMatch,
            PurchasingInvoicesApproveVariance,
            PurchasingInvoicesFinalize,
            AccountingPeriodsRead,
            AccountingPeriodsPropose,
            AccountingPeriodsApprove,
            AccountingPeriodsClose,
            AccountingPeriodsReopen,
            AccountingJournalsRead,
            AccountingPostingQueuesRead,
            AccountingNormalJournalDraftCreate,
            AccountingNormalJournalDraftApprove,
            AccountingJournalReversePropose,
            AccountingJournalReverseApprove,
            AccountingJournalGmApprove,
            AccountingApprovedSourceCatalogPrepare,
            AccountingApprovedSourceCatalogActivate,
            AccountingPostingMappingsRead,
            AccountingPostingMappingsPrepare,
            AccountingPostingMappingsActivate,
            AccountingFiscalClassificationsManage,
            AccountingAccountPlanRead,
            AccountingSubledgerReconciliationRead,
            AccountingSubledgerReconciliationManage,
            AccountingSubledgerReconciliationApprove,
            FinanceBankAccountRead,
            FinanceBankAccountPropose,
            FinanceBankAccountApprove,
            FinanceCashAccountRead,
            FinanceCashAccountPropose,
            FinanceCashAccountApprove,
            FinanceCashAccountPassivationPropose,
            FinanceCashAccountPassivationApprove,
            FinanceCashAccountReactivationPropose,
            FinanceCashAccountReactivationApprove,
            FinanceCreditLimitsRead,
            FinanceCreditLimitsPropose,
            FinanceCreditLimitsApprove,
            FinanceCollateralsRead,
            FinanceCollateralsRecord,
            FinanceOpeningBalancesRead,
            FinanceOpeningBalancesPropose,
            FinanceOpeningBalancesApprove,
            FinanceCreditsRead,
            FinanceCreditsPropose,
            FinanceCreditsApprove,
            FinanceOfficialInvoiceImportUpload,
            FinanceOfficialInvoiceImportApprove,
            FinanceOfficialSalesInvoicesRecord,
            FinanceOfficialSalesInvoicesApprove,
            FinanceOfficialSalesInvoicesWithdraw,
            FinanceManualReceiptDraftSave,
            FinanceManualReceiptDraftRead,
            FinanceManualReceiptAmountRead,
        FinanceManualReceiptRecord,
        FinanceManualReceiptReversePropose,
        FinanceManualReceiptReverseApprove,
        FinanceManualReceiptApprove,
        FinanceManualBankPaymentDraftSave,
        FinanceManualBankPaymentDraftRead,
        FinanceManualBankPaymentApprove,
        FinanceManualBankPaymentRecord,
        FinanceManualBankPaymentReversePropose,
        FinanceManualBankPaymentReverseApprove,
        FinanceExpensePaymentDraftSave,
        FinanceExpensePaymentDraftRead,
        FinanceExpensePaymentApprove,
        FinanceExpensePaymentRecord,
        FinanceCashTransfersRead,
        FinanceCashTransfersCommit,
        FinanceCashTransfersApprove,
        FinanceTreasuryBalanceRead,
        FinanceCustomerInstrumentRead,
        FinanceCustomerInstrumentAmountRead,
        FinanceCustomerInstrumentReceive,
        FinanceCustomerInstrumentStatusChange,
        FinanceCustomerInstrumentCollect,
        FinanceCustomerInstrumentEndorse,
        FinanceGivenInstrumentRead,
        FinanceGivenInstrumentAmountRead,
        FinanceGivenInstrumentIssue,
        FinanceGivenInstrumentPay,
        FinanceGivenInstrumentStatusChange,
        FinancePartyLedgerRead,
        FinancePartyLedgerAmountRead,
        FinancePartyBalanceTransfersRecord,
        FinanceExpenseClaimsSubmitOwn,
        FinanceExpenseClaimsManage,
        FinanceExpenseClaimsApprove,
        FinancePartyOffsetsPropose,
        FinancePartyOffsetsApprove,
        FinanceSupplierAdvancesLink,
        FinanceSupplierAdvanceOffsetsApprove,
        FinanceDbsRead,
        FinanceDbsPropose,
        FinanceDbsApprove,
        FinanceCompanyCardsRead,
        FinanceCompanyCardsPropose,
        FinanceCompanyCardsApprove,
        FinanceCompanyCardsRecord,
        FinanceBankStatementsImport,
        FinanceBankStatementsRead,
        FinanceBankStatementsMatch,
        FinanceOpenItemsRead,
        FinanceOpenItemsAmountRead,
        FinanceAllocationWrite,
        FinanceAllocationRead,
            DocumentsFilesRead,
            DocumentsFilesUpload,
            DocumentsFilesLink,
            DocumentsCompanyBrandingManage,
            DocumentsSalesTemplatePrepare,
            DocumentsSalesTemplatePublish,
            DocumentsInventoryTemplatePrepare,
            DocumentsInventoryTemplatePublish,
            DocumentsLogisticsTemplatePrepare,
            DocumentsLogisticsTemplatePublish,
            SettingsSalesDiscountLimitsManage,
            SettingsTaxMasterManage,
            SettingsSalesDeliveryTolerancesManage,
            SettingsSalesApprovalThresholdsManage,
            SettingsSalesQuotePoliciesManage,
            SettingsPurchaseInvoiceVariancePoliciesManage,
            SettingsGoodsReceiptOverdeliveryPoliciesManage,
            SettingsWeighingDifferencePoliciesManage,
            SettingsPurchaseOrderLineApprovalPoliciesManage,
            SettingsWarehouseTransferScaleManage,
            SettingsEInvoiceScenariosManage,
            SettingsUnitConversionPoliciesManage,
            SettingsUnitProfilesManage,
            SettingsMoneyProfilesManage,
            SettingsLoginRateLimitManage,
            SettingsWorkCenterCapacitiesManage,
            SettingsBankCsvMappingsManage,
            SettingsSegregationOfDutiesManage,
            SettingsSalesContractDiscountLimitManage,
            SettingsAccountingJournalGmApprovalLimitManage,
            SettingsCollateralTypesManage,
            SettingsFinanceOpeningPeriodManage,
            SettingsManufacturingScrapCostManage,
            SettingsNotificationRetentionManage,
            SettingsEmployeeAdvancePolicyManage,
            SettingsWorkApprovalDurationManage,
            SettingsAiGatewayManage,
            SettingsLegalDeadlineCalendarManage,
            SettingsLegalDeadlinesRead,
            SettingsDocumentNumberSeriesManage,
            SettingsReferenceListsManage,
            SettingsProductionReferenceListsManage,
            SettingsCostCentersManage,
            SettingsFixedAssetClassesManage,
            OrganizationFixedAssetsManage,
            OrganizationEmployeesManage,
            SettingsExchangeRatesRead,
            SettingsExchangeRatesCorrect,
            SettingsExchangeRatesImport,
            SettingsExchangeRatesHalfDayMark,
            SettingsExchangeRatesApprove,
            SettingsExchangeRatesApprovalDutiesManage,
            SettingsExchangeRatesApprovalDutiesSetupStart,
            SettingsExchangeRatesApprovalDutiesSetupApprove,
            SettingsManufacturingParameterProfilesRead,
            SettingsPoliciesPrepare,
            SettingsPoliciesApprove,
            SettingsPoliciesPublish,
            SettingsPoliciesPublishCritical,
            SettingsManufacturingParameterProfilesPrepare,
            SettingsManufacturingParameterProfilesApprove,
            SettingsManufacturingParameterProfilesPublish,
            SettingsManufacturingToleranceProfilesRead,
            SettingsManufacturingToleranceProfilesPrepare,
            SettingsManufacturingToleranceProfilesApprove,
            SettingsManufacturingToleranceProfilesPublish,
            IdentityAuditRead,
            IdentityAssignmentsRead,
            AiPanelUse,
            AiDecisionsRead,
            AiDocumentDraftsPrepare,
            AiDocumentDraftsSupplierConfirmation,
            AiKnowledgeApprove,
            AiEmailSend,
            IdentityUsersManage,
            PlatformSecurityEventsRead,
            WorkNotesWrite,
            WorkTasksAssign,
            WorkTasksComplete,
            WorkAssistantMemoryOversee,
            WorkApprovalsEscalate,
            WorkDelegationsManage,
            WorkOutboxRequeue,
            ReportingExport,
            ReportingAuditorPackageExport,
            ReportingIntercompanyRead,
            CounterpartyPartiesGroupCompanyLinkUpdate,
        ],
        StringComparer.Ordinal);

    public static bool IsKnown(string permission) => All.Contains(permission);

    public static bool IsCritical(string permission) => Critical.Contains(permission);

    public static bool RequiresCompanyWideScope(string permission) =>
        CompanyWideOnly.Contains(permission);
}
