/** URT-D124: the parent, planned and measured widths of the rolls of a slitting order, exactly as the server sent them. */

import type { OutputWidthView } from './contract'
import { OUTPUT_CLASS_LABEL } from './manufacturingText'
import { signedText } from './outputPieceText'
import { OUTPUT_WIDTH_TEXT as T } from './outputWidthText'
import styles from './OrderDetailPage.module.css'

export function OutputWidthTable({ outputs }: { readonly outputs: readonly OutputWidthView[] }) {
  if (outputs.length === 0) return null
  return (
    <section aria-labelledby="mfg-output-widths-heading" className={styles.section} data-testid="output-widths">
      <h2 id="mfg-output-widths-heading">{T.heading}</h2>
      <p className={styles.help}>{T.note}</p>
      <div className={styles.tableWrap}>
        <table className={styles.table}>
          <caption className={styles.help}>{T.caption}</caption>
          <thead>
            <tr>
              {[T.output, T.parent, T.outputClass, T.netKg, T.parentWidth, T.plannedWidth, T.measuredWidth, T.difference]
                .map((name) => <th key={name} scope="col">{name}</th>)}
            </tr>
          </thead>
          <tbody>
            {outputs.map((output) => (
              <tr key={output.outputId}>
                <th scope="row" className={styles.mono}>{output.outputId}</th>
                <td className={styles.mono}>{output.parentRollId}</td>
                <td>{OUTPUT_CLASS_LABEL[output.outputClass]}</td>
                <td>{output.netKg}</td>
                <td>{output.parentWidthMm ?? T.unknown}</td>
                <td>{output.plannedWidthMm ?? T.unknown}</td>
                <td>{output.measuredWidthMm ?? T.notMeasured}</td>
                <td>{output.differenceMm === null ? '—' : signedText(output.differenceMm)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}
