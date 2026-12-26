import { useEffect, useRef, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useLocation, useParams } from 'react-router'
import { DocumentsPanel } from '../documents/DocumentsPanel'
import { OWNER_KIND } from '../documents/contract'
import { productDetailPath } from '../product/capabilities'
import { CAPABILITY } from '../shell/capabilities'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import {
  INVENTORY_LABEL_TRANSFORMATION_CAPABILITY,
  INVENTORY_LABEL_CLASSIFICATION_WRITE_CAPABILITY,
  INVENTORY_MOVEMENT_TIMELINE_ROUTE,
  INVENTORY_PHYSICAL_ALLOCATION_WRITE_CAPABILITY,
  INVENTORY_STOCK_COUNT_APPROVE_CAPABILITY,
  INVENTORY_STOCK_COUNT_RECORD_CAPABILITY,
  INVENTORY_STOCK_SCRAP_APPROVE_CAPABILITY,
  INVENTORY_STOCK_SCRAP_RECORD_CAPABILITY,
  inventoryLabelTracePath,
  inventoryOpeningDetailPath,
  movementTimelineEntryState,
} from './capabilities'
import { ALLOCATION_PIECE_TEXT as PT } from './allocationPieceText'
import { LABEL_TRACE_TEXT } from './labelTraceText'
import { MOVEMENT_KIND_TEXT, MOVEMENT_TIMELINE_TEXT } from './movementTimelineText'
import { fetchInventoryLabelDetail } from './labelDetailApi'
import { fetchInventoryLabelPhysicalV2 } from './labelPhysicalApiV2'
import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
import { InventoryLabelPhysicalSummaryV2 } from './InventoryLabelPhysicalSummaryV2'
import { LabelAllocationPanel } from './LabelAllocationPanel'
import { LabelTransformationPanel } from './LabelTransformationPanel'
import { LabelClassificationPanel } from './LabelClassificationPanel'
import { LabelCostClassPanel } from './LabelCostClassPanel'
import { LabelLotTracePanel } from './LabelLotTracePanel'
import { StockCountPanel } from './StockCountPanel'
import { BaseUnitStockScrapPanel } from './BaseUnitStockScrapPanel'
import { BaseUnitAllocationPanel } from './BaseUnitAllocationPanel'
import { StockScrapPanel } from './StockScrapPanel'
import { LabelPrintPanel } from './LabelPrintPanel'
import type { InventoryLabelDetailWithMovementTimeline } from './labelDetailContract'
import { inventoryLabelDetailPath } from './labelDetailRoute'
import {
  carriedStockSearch,
  parseRowActionTarget,
  ROW_ACTION_TARGET,
  stockPositionsPath,
  type RowActionTarget,
} from './stockRowActions'
import styles from './inventory.module.css'
import { RecordNotesSection } from '../work/RecordNotesSection'

const DIRECTION_TEXT = { In: 'Giriş', Out: 'Çıkış' } as const

const GENEALOGY_KIND_TEXT = { Split: 'Bölme', Merge: 'Birleştirme', Manufacturing: 'Üretim' } as const

export function InventoryLabelDetailPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const { labelId } = useParams()
  const location = useLocation()
  return <InventoryLabelDetailView
    key={`${namespace ?? 'no-context'}::${labelId ?? ''}::${shell.routeEntryGeneration}`}
    namespace={namespace}
    labelId={labelId}
    target={parseRowActionTarget(location.search)}
    stockSearch={carriedStockSearch(location.state)}
  />
}

/**
 * AT-063: the ST-02 panel an ST-01 row action opened. Once the detail is on screen the panel is scrolled into view and
 * receives focus, once per arrival; it is a plain wrapper, the panel inside keeps its own rules and commands.
 */
function ActionTarget({ id, target, children }: {
  readonly id: RowActionTarget
  readonly target: RowActionTarget | null
  readonly children: ReactNode
}) {
  const element = useRef<HTMLDivElement>(null)
  const focused = useRef(false)
  const active = id === target
  useEffect(() => {
    if (!active || focused.current || element.current === null) return
    focused.current = true
    element.current.scrollIntoView?.({ block: 'start' })
    element.current.focus()
  }, [active])
  return <div ref={element} id={`islem-${id}`} tabIndex={active ? -1 : undefined} data-row-action-target={id}>{children}</div>
}

function InventoryLabelDetailView({ namespace, labelId, target, stockSearch }: {
  readonly namespace: string | null
  readonly labelId: string | undefined
  readonly target: RowActionTarget | null
  readonly stockSearch: string | null
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const canReadProduct = hasCapability(shell, CAPABILITY.productItemsDetail)
  const canReadLabel = hasCapability(shell, CAPABILITY.inventoryStockPositionsList)
  const canOpenOpening = hasCapability(shell, CAPABILITY.inventoryOpeningStockRecord)
  const canTransform = hasCapability(shell, INVENTORY_LABEL_TRANSFORMATION_CAPABILITY)
  const canClassify = hasCapability(shell, INVENTORY_LABEL_CLASSIFICATION_WRITE_CAPABILITY)
  const canRecordCount = hasCapability(shell, INVENTORY_STOCK_COUNT_RECORD_CAPABILITY)
  const canApproveCount = hasCapability(shell, INVENTORY_STOCK_COUNT_APPROVE_CAPABILITY)
  const canRecordScrap = hasCapability(shell, INVENTORY_STOCK_SCRAP_RECORD_CAPABILITY)
  const canApproveScrap = hasCapability(shell, INVENTORY_STOCK_SCRAP_APPROVE_CAPABILITY)
  const canChangeAllocations = hasCapability(shell, INVENTORY_PHYSICAL_ALLOCATION_WRITE_CAPABILITY)
  const canReadSalesOrder = hasCapability(shell, CAPABILITY.salesDraftsDetail)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const actorId = shell.activeContext?.userId ?? null
  const query = useQuery({
    queryKey: ['inventory-label-detail', namespace, labelId, shell.routeEntryGeneration],
    enabled: namespace !== null && companyId !== null && labelId !== undefined,
    retry: false,
    queryFn: async ({ signal }): Promise<ViewOutcome<InventoryLabelDetailWithMovementTimeline | InventoryLabelPhysicalV2>> => {
      const snapshot = boundary.capture()
      const result = await fetchInventoryLabelDetail(companyId!, labelId!, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      if (result.type === 'http' && result.status === 503 && typeof result.body === 'object' && result.body !== null
        && 'code' in result.body && result.body.code === 'inventory_label_detail_unavailable') {
        const physical = await fetchInventoryLabelPhysicalV2(companyId!, labelId!, signal)
        if (physical.type === 'http' && (physical.status === 401 || physical.status === 403)) boundary.report(physical.status, snapshot)
        if (physical.type === 'ok-single') return physical.data.quantityKind === 'BaseUnit' ? physical : { type: 'malformed' as const }
        return physical
      }
      return result
    },
  })
  const state = (query.isPending
    ? { kind: 'initial-loading' }
    : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<InventoryLabelDetailWithMovementTimeline | InventoryLabelPhysicalV2>

  if (companyId === null || namespace === null) {
    return <main className={styles.page}><StateBlock state={{ kind: 'no-authorized-company' }} subject="etiket" /></main>
  }
  if (state.kind !== 'ready') {
    return <main className={styles.page}><StateBlock state={state} subject="etiket" onRetry={() => void query.refetch()} /></main>
  }

  if ('quantityKind' in state.data) {
    if (state.data.quantityKind !== 'BaseUnit' || state.data.companyId !== companyId || state.data.labelId !== labelId) {
      return <div className={styles.page}><StateBlock state={{ kind: 'malformed-response' }} subject="etiket" onRetry={() => void query.refetch()} /></div>
    }
    return <InventoryLabelPhysicalSummaryV2 detail={state.data} canReadProduct={canReadProduct} stockSearch={stockSearch}
      actions={<>{canRecordScrap || canApproveScrap ? <BaseUnitStockScrapPanel label={state.data} namespace={namespace} entry={shell.routeEntryGeneration}
        actor={actorId} canRecord={canRecordScrap} canApprove={canApproveScrap} onChanged={() => void query.refetch()} /> : null}
        {canChangeAllocations ? <BaseUnitAllocationPanel label={state.data} namespace={namespace} entry={shell.routeEntryGeneration}
          actor={actorId} enabled={canChangeAllocations} onChanged={() => void query.refetch()} /> : null}</>} />
  }
  const { labelVersion, identity, balances, genealogy, movementTimeline } = state.data
  // KLN-D119: the piece column appears only when the server reported pieces at some position.
  const showPositionPieces = balances.positions.some((position) => position.pieceCount !== undefined)
  const offered: Readonly<Record<RowActionTarget, boolean>> = {
    [ROW_ACTION_TARGET.genealogy]: true,
    [ROW_ACTION_TARGET.allocations]: canChangeAllocations,
    [ROW_ACTION_TARGET.release]: canChangeAllocations,
    [ROW_ACTION_TARGET.count]: canRecordCount || canApproveCount,
    [ROW_ACTION_TARGET.scrap]: canRecordScrap || canApproveScrap,
    [ROW_ACTION_TARGET.transformation]: canTransform && actorId !== null,
    [ROW_ACTION_TARGET.print]: canReadLabel && actorId !== null,
  }
  if (identity.companyId !== companyId || identity.labelId !== labelId || balances.labelId !== labelId ||
    genealogy.labelId !== labelId || movementTimeline.labelId !== labelId) {
    return <main className={styles.page}><StateBlock state={{ kind: 'malformed-response' }} subject="etiket" onRetry={() => void query.refetch()} /></main>
  }
  return <main className={styles.page}>
    {stockSearch !== null
      ? <nav aria-label="Stok pozisyonu"><Link to={stockPositionsPath(stockSearch)}>← Stok pozisyonlarına dön</Link></nav>
      : null}
    <header className={styles.header}>
      <div><h1>{identity.code}</h1></div>
      <span>{identity.documentStatus}</span>
    </header>
    {canReadLabel && actorId !== null ? <ActionTarget id={ROW_ACTION_TARGET.print} target={target}><LabelPrintPanel labelId={identity.labelId} companyId={companyId}
      actorId={actorId} namespace={namespace} /></ActionTarget> : null}
    {target !== null && !offered[target]
      ? <p role="status">İstenen işlem bu etikette sizin için açık değil; etiket bilgileri gösteriliyor.</p>
      : null}
    <RecordNotesSection recordType="stock-label" recordId={identity.labelId} />

    <section aria-labelledby="label-identity-heading">
      <h2 id="label-identity-heading">Etiket ve lot kimliği</h2>
      <dl className={styles.facts}>
        <div><dt>Etiket kimliği</dt><dd className={styles.mono}>{identity.labelId}</dd></div>
        <div><dt>Etiket sürümü</dt><dd>{labelVersion}</dd></div>
        <div><dt>Ürün</dt><dd className={styles.mono}>{identity.productId}<br />{canReadProduct
          ? <Link to={productDetailPath(identity.productId)}>Ürün kartı</Link>
          : <span>Ürün kartı</span>}</dd></div>
        <div><dt>Lot</dt><dd className={styles.mono}>{identity.lotId}</dd></div>
        <div><dt>Döküm</dt><dd>{identity.heatNumber ?? identity.lot.heatNumber ?? '—'}</dd></div>
        <div><dt>Rulo</dt><dd>{identity.coilNumber ?? identity.lot.coilNumber ?? '—'}</dd></div>
        <div><dt>Kalite sınıfı</dt><dd>{identity.classification ?? 'Sınıflandırılmamış'}</dd></div>
        <div><dt>Fiziksel miktar</dt><dd>{balances.physicalKg} kg</dd></div>
        <div><dt>Serbest</dt><dd>{balances.freeKg} kg</dd></div>
        <div><dt>Bloklu</dt><dd>{balances.blockedKg} kg</dd></div>
        {balances.physicalPieces === undefined ? null
          : <div><dt>{PT.labelPhysicalPieces}</dt><dd data-testid="inventory-label-physical-pieces">{PT.pieces(balances.physicalPieces)}</dd></div>}
        {balances.freePieces === undefined ? null
          : <div><dt>{PT.labelFreePieces}</dt><dd data-testid="inventory-label-free-pieces">{PT.pieces(balances.freePieces)}</dd></div>}
        {balances.blockedPieces === undefined ? null
          : <div><dt>{PT.labelBlockedPieces}</dt><dd data-testid="inventory-label-blocked-pieces">{PT.pieces(balances.blockedPieces)}</dd></div>}
      </dl>
    </section>

    <section aria-labelledby="label-position-heading">
      <h2 id="label-position-heading">Sahiplik ve konum</h2>
      {balances.positions.length === 0
        ? <p>Bu etiket için fiziksel stok konumu yok.</p>
        : <div className={styles.tableWrap}><table>
          <thead><tr><th>Sahip</th><th>Gözeten</th><th>Lokasyon</th><th>Durum</th><th>Miktar</th>{showPositionPieces ? <th scope="col">{PT.positionPieces}</th> : null}</tr></thead>
          <tbody>{balances.positions.map((position, index) => <tr key={`${position.locationId}:${position.ownerId}:${position.custodianId}:${position.block}:${index}`}>
            <td>{position.ownerKind}<br /><span className={styles.mono}>{position.ownerId}</span></td>
            <td>{position.custodianKind}<br /><span className={styles.mono}>{position.custodianId}</span></td>
            <td className={styles.mono}>{position.locationId}</td>
            <td>{position.block}</td>
            <td>{position.quantityKg} kg</td>
            {showPositionPieces
              ? <td>{position.pieceCount === undefined ? PT.positionNoPieces : PT.pieces(position.pieceCount)}</td>
              : null}
          </tr>)}</tbody>
        </table></div>}
    </section>

    <section aria-labelledby="label-movement-heading">
      <h2 id="label-movement-heading">Stok hareketleri</h2>
      {movementTimeline.entries.length === 0
        ? <p>Bu etiket için stok hareketi yok.</p>
        : <div className={styles.tableWrap}><table>
          <thead><tr><th>Zaman</th><th>Hareket</th><th>Kaynak</th><th>Yön</th><th>Konum</th><th>Durum</th><th>Miktar</th></tr></thead>
          <tbody>{movementTimeline.entries.flatMap((movement) => movement.lines.map((line) => <tr key={`${movement.movementId}:${line.sequence}`}>
            <td>{movement.occurredAtUtc}</td>
            <td>{MOVEMENT_KIND_TEXT[movement.kind]}<br /><span className={styles.mono}>…{movement.movementId.slice(-8)}</span></td>
            <td>{movement.sourceKind}<br /><span className={styles.mono}>{canOpenOpening &&
              movement.kind === 'Receipt' && movement.sourceKind === 'inventory.opening-count'
                ? <Link to={inventoryOpeningDetailPath(movement.sourceId)} aria-label="Açılış sayımını aç">…{movement.sourceId.slice(-8)}</Link>
                : <>…{movement.sourceId.slice(-8)}</>}</span></td>
            <td>{DIRECTION_TEXT[line.direction]}</td>
            <td className={styles.mono}>{line.locationId}</td>
            <td>{line.block}</td>
            <td>{line.quantityKg} kg</td>
          </tr>))}</tbody>
        </table></div>}
      {movementTimeline.windowFull ? <p>Daha eski stok hareketleri bu görünümde yer almıyor.</p> : null}
      {canReadLabel
        ? <p>
          <Link to={INVENTORY_MOVEMENT_TIMELINE_ROUTE} state={movementTimelineEntryState(identity.labelId, stockSearch)}>
            {MOVEMENT_TIMELINE_TEXT.entryLink}
          </Link>{' '}
          <span>{MOVEMENT_TIMELINE_TEXT.entryNote}</span>
        </p>
        : null}
      {canReadLabel
        ? <p data-label-trace-entry="">
          <Link to={inventoryLabelTracePath(identity.labelId, 'forward')}>{LABEL_TRACE_TEXT.entryForward}</Link>{' '}
          <Link to={inventoryLabelTracePath(identity.labelId, 'backward')}>{LABEL_TRACE_TEXT.entryBackward}</Link>{' '}
          <span>{LABEL_TRACE_TEXT.entryNote}</span>
        </p>
        : null}
    </section>

    <ActionTarget id={ROW_ACTION_TARGET.genealogy} target={target}><section aria-labelledby="label-genealogy-heading">
      <h2 id="label-genealogy-heading">Soy ağacı</h2>
      {genealogy.edges.length === 0
        ? <p>Bu etiket için bölme veya birleştirme kaydı yok.</p>
        : <div className={styles.tableWrap}><table>
          <thead><tr><th>İşlem</th><th>Tür</th><th>Zaman</th><th>Kaynak</th><th>Çıktı</th></tr></thead>
          <tbody>{genealogy.edges.map((edge) => <tr key={`${edge.transformationId}:${edge.sourceLabelId}:${edge.outputLabelId}`}>
            <td className={styles.mono}>…{edge.transformationId.slice(-8)}</td>
            <td>{GENEALOGY_KIND_TEXT[edge.kind]}</td>
            <td>{edge.occurredAtUtc}</td>
            <td>{canReadLabel
              ? <Link to={inventoryLabelDetailPath(edge.sourceLabelId)}>{edge.sourceCode}</Link>
              : edge.sourceCode}<br />{edge.sourceQuantityKg} kg · sürüm {edge.sourceLabelVersion}</td>
            <td>{canReadLabel
              ? <Link to={inventoryLabelDetailPath(edge.outputLabelId)}>{edge.outputCode}</Link>
              : edge.outputCode}<br />{edge.outputQuantityKg} kg · sürüm {edge.outputLabelVersion}</td>
          </tr>)}</tbody>
        </table></div>}
      {genealogy.windowFull ? <p>Daha eski soy ağacı kayıtları bu görünümde yer almıyor.</p> : null}
    </section></ActionTarget>

    {canChangeAllocations
      ? <ActionTarget id={ROW_ACTION_TARGET.allocations} target={target === ROW_ACTION_TARGET.release ? ROW_ACTION_TARGET.allocations : target}><LabelAllocationPanel
        key={`${identity.labelId}:allocations`}
        labelId={identity.labelId}
        companyId={companyId}
        namespace={namespace}
        routeEntry={shell.routeEntryGeneration}
        onChanged={() => void query.refetch()}
        canReadSalesOrder={canReadSalesOrder}
        startRelease={target === ROW_ACTION_TARGET.release}
      /></ActionTarget>
      : null}

    {canTransform && actorId !== null
      ? <ActionTarget id={ROW_ACTION_TARGET.transformation} target={target}><LabelTransformationPanel
        key={identity.labelId}
        label={{
          labelId: identity.labelId, labelVersion, code: identity.code, productId: identity.productId,
          lotId: identity.lotId, heatNumber: identity.heatNumber, coilNumber: identity.coilNumber,
          physicalKg: balances.physicalKg, positions: balances.positions,
        }}
        companyId={companyId}
        actorId={actorId}
        canOpenLabels={canReadLabel}
        onRecorded={() => void query.refetch()}
      /></ActionTarget>
      : null}

    {canClassify && actorId !== null && namespace !== null
      ? <LabelClassificationPanel
        key={`${identity.labelId}:classification:${labelVersion}`}
        labelId={identity.labelId}
        labelVersion={labelVersion}
        current={identity.classification}
        namespace={namespace}
        actorId={actorId}
        companyId={companyId}
        onChanged={() => void query.refetch()}
      />
      : null}

    {canReadLabel
      ? <LabelCostClassPanel key={`${identity.labelId}:cost-class`} labelId={identity.labelId} labelVersion={labelVersion}
        companyId={companyId} namespace={namespace} onChanged={() => void query.refetch()} />
      : null}

    {canReadLabel
      ? <LabelLotTracePanel key={`${identity.labelId}:lot-trace`} labelId={identity.labelId} labelVersion={labelVersion}
        companyId={companyId} namespace={namespace} />
      : null}

    {canRecordCount || canApproveCount
      ? <ActionTarget id={ROW_ACTION_TARGET.count} target={target}><StockCountPanel
        key={`${identity.labelId}:stock-count`}
        label={{ labelId: identity.labelId, labelVersion, positions: balances.positions }}
        companyId={companyId}
        namespace={namespace}
        routeEntry={shell.routeEntryGeneration}
        actorId={actorId}
        canRecord={canRecordCount}
        canApprove={canApproveCount}
        onChanged={() => void query.refetch()}
      /></ActionTarget>
      : null}

    {canRecordScrap || canApproveScrap
      ? <ActionTarget id={ROW_ACTION_TARGET.scrap} target={target}><StockScrapPanel
        key={`${identity.labelId}:stock-scrap`}
        label={{ labelId: identity.labelId, labelVersion, positions: balances.positions }}
        companyId={companyId}
        namespace={namespace}
        routeEntry={shell.routeEntryGeneration}
        actorId={actorId}
        canRecord={canRecordScrap}
        canApprove={canApproveScrap}
        onChanged={() => void query.refetch()}
      /></ActionTarget>
      : null}

    <section aria-labelledby="label-document-heading">
      <h2 id="label-document-heading">Belgeler ve basımlar</h2>
      <p>Gerekli belgeler: {identity.requiredDocuments.length === 0 ? 'Yok' : identity.requiredDocuments.join(', ')}</p>
      <p>Ekli belge: {identity.documents.length}</p>
      <p>Basım: {identity.prints.length}</p>
    </section>

    <DocumentsPanel
      ownerKind={OWNER_KIND.inventoryMaterialLabel}
      ownerId={identity.labelId}
      companyId={companyId}
      namespace={namespace}
      entryGeneration={shell.routeEntryGeneration}
    />
  </main>
}
