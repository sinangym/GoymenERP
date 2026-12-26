import { useState, type FormEvent } from "react";
import type { CustomerReturnStatus } from "./customerReturnContract";
import {
  canRetryCustomerReturnAttempt,
  isCustomerReturnContextCurrent,
  type CustomerReturnDecisionController,
  type CustomerReturnReadState,
  type CustomerReturnRequestController,
} from "./customerReturnApi";
import type { CustomerReturnContext } from './customerReturnApi';
import { CustomerReturnWeighing, CustomerReturnWeighingFacts } from './CustomerReturnWeighing';
import { customerReturnText as text } from "./customerReturnText";
import { CustomerReturnSendBacks } from './CustomerReturnSendBacks';

export interface CustomerReturnVisibility {
  canRead: boolean;
  canRequest: boolean;
  canApprove: boolean;
  canReject: boolean;
}

export interface CustomerReturnDeliveryOption {
  sourceDeliveryId: string;
  label: string;
  deliveredQuantity: string;
  unitId: string;
  /** KIM-D66: the pieces the source shipment of a kg line carried; absent when it carried none. */
  shippedPieces?: number;
}

export interface CustomerReturnPanelProps {
  available: boolean;
  contextBinding: string;
  instructionVersion: string;
  visibility: CustomerReturnVisibility;
  readState: CustomerReturnReadState;
  deliveryOptions: readonly CustomerReturnDeliveryOption[];
  requestController?: CustomerReturnRequestController;
  decisionController?: CustomerReturnDecisionController;
  requestCompletionVisible?: boolean;
  decisionCompletionVisible?: boolean;
  readonly weighingContext?: CustomerReturnContext;
  readonly canRecordWeighing?: boolean;
  readonly onWeighingRecorded?: () => void;
}

function statusLabel(status: CustomerReturnStatus): string {
  if (status === "Approved") return text.approved;
  if (status === "Rejected") return text.rejected;
  return text.pending;
}

function CommandStateNotice({
  controller,
  completionVisible = false,
}: {
  controller: CustomerReturnRequestController | CustomerReturnDecisionController;
  completionVisible?: boolean;
}) {
  const state = controller.state;
  if (state.type === "idle") return completionVisible ? <p role="status">{text.commandSucceeded}</p> : null;
  if (state.type === "sending") return <p role="status">{text.sending}</p>;
  if (state.type === "failed") return <p role="alert">{text.commandFailed}</p>;
  if (state.type === "succeeded") return <p role="status">{text.commandSucceeded}</p>;

  return (
    <div role="alert">
      <p>{text.unknown}</p>
      <button type="button" onClick={controller.retrySameAttempt}>{text.retry}</button>
      <button type="button" onClick={controller.abandonUnknownAttempt}>{text.abandon}</button>
    </div>
  );
}

export function CustomerReturnPanel({
  available,
  contextBinding,
  instructionVersion,
  visibility,
  readState,
  deliveryOptions,
  requestController,
  decisionController,
  requestCompletionVisible = false,
  decisionCompletionVisible = false,
  weighingContext, canRecordWeighing = false, onWeighingRecorded,
}: CustomerReturnPanelProps) {
  const [deliveryId, setDeliveryId] = useState(deliveryOptions[0]?.sourceDeliveryId ?? "");
  const [quantity, setQuantity] = useState("");
  const [pieces, setPieces] = useState("");
  const [reason, setReason] = useState("");
  const [occurredAtUtc, setOccurredAtUtc] = useState("");
  const [held, setHeld] = useState<Record<string, string>>({})
  const [decisionNotes, setDecisionNotes] = useState<Record<string, string>>({});
  const requestLocked = requestController !== undefined
    && requestController.state.type !== "idle"
    && requestController.state.type !== "failed";
  const decisionLocked = decisionController !== undefined
    && decisionController.state.type !== "idle"
    && decisionController.state.type !== "failed";

  if (!available) {
    return <section aria-label={text.title}><p>{text.unavailable}</p></section>;
  }

  if (!visibility.canRead) {
    return <section aria-label={text.title}><p>{text.neutralNotFound}</p></section>;
  }

  if (readState.type === "unavailable") {
    return <section aria-label={text.title}><p>{text.unavailable}</p></section>;
  }

  if (!isCustomerReturnContextCurrent(contextBinding, readState.binding)) {
    return <section aria-label={text.title}><p>{text.neutralNotFound}</p></section>;
  }

  if (readState.type === "loading") {
    return <section aria-label={text.title}><p role="status">{text.loading}</p></section>;
  }

  if (readState.type === "failed") {
    return (
      <section aria-label={text.title}>
        <p role="alert">{text.failed}</p>
        {decisionController ? <CommandStateNotice controller={decisionController} completionVisible={decisionCompletionVisible} /> : null}
        {requestController ? <CommandStateNotice controller={requestController} completionVisible={requestCompletionVisible} /> : null}
      </section>
    );
  }

  const submitRequest = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!requestController || !visibility.canRequest || deliveryId.length === 0) return;
    if (requestController.state.type !== "idle" && requestController.state.type !== "failed") return;

    const shippedPieces = deliveryOptions.find((option) => option.sourceDeliveryId === deliveryId)?.shippedPieces;
    const pieceCount = shippedPieces !== undefined && /^[1-9]\d{0,8}$/.test(pieces.trim()) ? Number(pieces.trim()) : undefined;
    if (shippedPieces !== undefined && (pieceCount === undefined || pieceCount > shippedPieces)) return;

    requestController.submit({
      ...(pieceCount === undefined ? {} : { pieceCount }),
      sourceDeliveryId: deliveryId,
      expectedInstructionVersion: instructionVersion,
      quantity: quantity.trim(),
      reason: reason.trim(),
      occurredAtUtc: new Date(occurredAtUtc).toISOString(),
    });
  };

  return (
    <section aria-label={text.title}>
      <h2>{text.title}</h2>

      {readState.returns.length === 0 ? <p>{text.empty}</p> : (
        <ul>
          {readState.returns.map((customerReturn) => (
            <li key={customerReturn.customerReturnId}>
              <p>{customerReturn.quantity}{customerReturn.pieceCount === undefined ? null : ` (${text.pieceCountOf(customerReturn.pieceCount)})`} - {statusLabel(customerReturn.status)}</p>
              <p>{customerReturn.reason}</p>
              {customerReturn.heldLocation && customerReturn.heldResponsible
                ? <p>{text.heldFacts(customerReturn.heldLocation, customerReturn.heldResponsible)}</p> : null}
              {customerReturn.weighing ? <CustomerReturnWeighingFacts value={customerReturn.weighing} /> : null}
              {weighingContext?.quantityUnit === 'Piece' && customerReturn.status === 'Pending' && !customerReturn.weighing ? <p>{text.weighingPending}</p> : null}
              {weighingContext && customerReturn.status !== 'Pending'
                ? <CustomerReturnSendBacks companyId={weighingContext.companyId} customerReturnId={customerReturn.customerReturnId} /> : null}
              {weighingContext && canRecordWeighing && onWeighingRecorded ? <CustomerReturnWeighing context={weighingContext} customerReturn={customerReturn} canRecord={canRecordWeighing} onRecorded={onWeighingRecorded} /> : null}
              {customerReturn.status === "Pending" && (visibility.canApprove || visibility.canReject) && decisionController ? (
                <div>
                  <label>
                    {text.note}
                    <input
                      value={decisionNotes[customerReturn.customerReturnId] ?? ""}
                      onChange={(event) => setDecisionNotes((current) => ({
                        ...current,
                        [customerReturn.customerReturnId]: event.target.value,
                      }))}
                    />
                  </label>
                  {visibility.canReject ? (
                    <>
                      {(['heldLocation', 'heldResponsible'] as const).map((field) => (
                        <label key={field}>
                          {text[field]}
                          <input maxLength={200} value={held[`${field}:${customerReturn.customerReturnId}`] ?? ""}
                            onChange={(event) => setHeld((current) => ({ ...current,
                              [`${field}:${customerReturn.customerReturnId}`]: event.target.value }))} />
                        </label>
                      ))}
                      <p>{text.rejectNeeds}</p>
                    </>
                  ) : null}
                  {visibility.canApprove && (weighingContext?.quantityUnit !== 'Piece' || customerReturn.weighing !== undefined) ? (
                    <button
                      type="button"
                      disabled={decisionLocked}
                      onClick={() => decisionController.submit({
                        customerReturnId: customerReturn.customerReturnId,
                        expectedVersion: customerReturn.version,
                        action: "approve",
                        note: decisionNotes[customerReturn.customerReturnId]?.trim() || null,
                      })}
                    >
                      {text.approve}
                    </button>
                  ) : null}
                  {visibility.canReject ? (
                    <button
                      type="button"
                      disabled={decisionLocked || !decisionNotes[customerReturn.customerReturnId]?.trim()
                        || !held[`heldLocation:${customerReturn.customerReturnId}`]?.trim()
                        || !held[`heldResponsible:${customerReturn.customerReturnId}`]?.trim()}
                      onClick={() => decisionController.submit({
                        customerReturnId: customerReturn.customerReturnId,
                        expectedVersion: customerReturn.version,
                        action: "reject",
                        note: decisionNotes[customerReturn.customerReturnId]?.trim() || null,
                        heldLocation: held[`heldLocation:${customerReturn.customerReturnId}`]?.trim() ?? null,
                        heldResponsible: held[`heldResponsible:${customerReturn.customerReturnId}`]?.trim() ?? null,
                      })}
                    >
                      {text.reject}
                    </button>
                  ) : null}
                </div>
              ) : null}
            </li>
          ))}
        </ul>
      )}

      {decisionController && isCustomerReturnContextCurrent(contextBinding, decisionController.state.type === "idle" ? contextBinding : decisionController.state.binding)
        ? <CommandStateNotice controller={decisionController} completionVisible={decisionCompletionVisible} />
        : null}

      {visibility.canRequest && requestController && deliveryOptions.length > 0 ? (
        <form onSubmit={submitRequest}>
          <h3>{text.requestTitle}</h3>
          <label>
            {text.delivery}
            <select value={deliveryId} onChange={(event) => setDeliveryId(event.target.value)} required>
              {deliveryOptions.map((option) => (
                <option key={option.sourceDeliveryId} value={option.sourceDeliveryId}>
                  {option.label} ({option.deliveredQuantity})
                </option>
              ))}
            </select>
          </label>
          <label>
            {text.quantity}
            <input value={quantity} onChange={(event) => setQuantity(event.target.value)} inputMode="decimal" required />
          </label>
          {deliveryOptions.find((option) => option.sourceDeliveryId === deliveryId)?.shippedPieces === undefined ? null : (
            <label>
              {text.pieces}
              <input value={pieces} onChange={(event) => setPieces(event.target.value)} inputMode="numeric" required />
            </label>
          )}
          <label>
            {text.reason}
            <textarea value={reason} onChange={(event) => setReason(event.target.value)} required />
          </label>
          <label>
            {text.occurredAt}
            <input
              type="datetime-local"
              value={occurredAtUtc}
              onChange={(event) => setOccurredAtUtc(event.target.value)}
              required
            />
          </label>
          <button type="submit" disabled={requestLocked}>{text.request}</button>
          {isCustomerReturnContextCurrent(contextBinding, requestController.state.type === "idle" ? contextBinding : requestController.state.binding)
            ? <CommandStateNotice controller={requestController} completionVisible={requestCompletionVisible} />
            : null}
        </form>
      ) : null}
    </section>
  );
}

export function customerReturnAttemptIsFrozen(
  controller: CustomerReturnRequestController | CustomerReturnDecisionController | undefined,
): boolean {
  return controller !== undefined && canRetryCustomerReturnAttempt(controller.state);
}
