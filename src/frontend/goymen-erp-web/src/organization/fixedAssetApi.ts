/**
 * İP-15 / FNS-D146 client — reads the company's fixed asset cards and choices, opens a card and records a new version
 * through the shared transport (`readJson` / `send`). The writes are 204; the screen reads again afterwards.
 */

import type { ViewOutcome } from '../shell/uiState'
import { noBody, readJson, send, type CommandContext, type CommandOutcome } from '../settings/discountLimitApi'
import {
  FIXED_ASSETS_PATH,
  FIXED_ASSET_CHOICES_PATH,
  decodeFixedAssetChoices,
  decodeFixedAssetList,
  fixedAssetVersionsPath,
  type CreateFixedAssetBody,
  type FixedAsset,
  type FixedAssetChoices,
  type RecordFixedAssetBody,
} from './fixedAssetContract'

export function fetchFixedAssets(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<readonly FixedAsset[]>> {
  return readJson(FIXED_ASSETS_PATH, companyId, decodeFixedAssetList, signal)
}

export function fetchFixedAssetChoices(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<FixedAssetChoices>> {
  return readJson(FIXED_ASSET_CHOICES_PATH, companyId, decodeFixedAssetChoices, signal)
}

export function createFixedAsset(context: CommandContext, body: CreateFixedAssetBody, signal?: AbortSignal): Promise<CommandOutcome<true>> {
  return send<true>('POST', FIXED_ASSETS_PATH, context, body, 204, noBody, signal)
}

export function recordFixedAssetVersion(
  context: CommandContext,
  fixedAssetId: string,
  body: RecordFixedAssetBody,
  signal?: AbortSignal,
): Promise<CommandOutcome<true>> {
  return send<true>('POST', fixedAssetVersionsPath(fixedAssetId), context, body, 204, noBody, signal)
}
