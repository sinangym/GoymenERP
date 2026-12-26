import { COST_SCOPE_TEXT as T } from './orderCostText'

/** URT-D127: one entry of a list of cost figures, saying that they hold the material alone. */
export const CostScopeEntry = () => <><dt>{T.label}</dt><dd data-testid="cost-scope"><strong>{T.materialOnly}</strong>. {T.help}</dd></>

export const CostScopeNote = () => <p data-testid="cost-scope"><strong>{T.materialOnly}</strong>. {T.help}</p>
