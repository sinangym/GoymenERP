import { NUMBER_ENTRY_TEXT } from '../shared/number/numberEntryText'

/**
 * Shown wherever a typed number is refused because its dot may be a thousands or a decimal separator. K-104: the one sentence
 * lives in `NUMBER_ENTRY_TEXT.ambiguous` (YOL-D268, pinned against the server constant); this name only re-exports it.
 */
export const AMBIGUOUS_NUMBER_HINT = NUMBER_ENTRY_TEXT.ambiguous
