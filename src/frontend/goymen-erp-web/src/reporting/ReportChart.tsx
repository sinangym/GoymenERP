/**
 * AG-032 (Q-05, 22 Dec 2026): the shared report-chart layer. A chart sits under the report it belongs to and is fed by the SAME
 * server answer as the table (the same query, the same authorization; no second read, no new permission). It shows the table's
 * state while that answer is not a drawable one — loading, a named refusal, 401/403/404/409/503, a malformed answer, an empty
 * result — and draws nothing from an answer the chart body cannot read in full (malformed, never drawn from blanks).
 *
 * The chart is opened on demand (a button with `aria-expanded`), so the report's table and cards stay the page's primary
 * reading. Each figure carries a heading and a text equivalent: a description and a table of exactly the numbers drawn.
 */

import { useId, useState, type ReactNode } from 'react'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { Button } from '../ui/Button'
import { EChart, type EChartOption } from '../ui/charts/EChart'
import type { ReportTable } from './reportingContract'
import { REPORTING_TEXT as T } from './reportingText'
import styles from './Reporting.module.css'

/** A report's chart content for a decoded table that its `readable` check accepted. */
export type ReportChartBody = (props: { readonly table: ReportTable }) => ReactNode

export interface ReportChartSpec {
  /** False when the answer does not carry every figure the chart draws; the panel then shows the malformed state. */
  readonly readable: (table: ReportTable) => boolean
  readonly Body: ReportChartBody
}

export function ReportChartPanel({ title, outcome, problem, onRetry, spec }: {
  readonly title: string
  /** The table's own query answer (undefined while it loads). */
  readonly outcome: ViewOutcome<ReportTable> | undefined
  /** The table's named refusal text, when the page shows one. */
  readonly problem: string | null
  readonly onRetry: () => void
  readonly spec: ReportChartSpec
}) {
  const [open, setOpen] = useState(false)
  const id = useId()
  const heading = `${id}-heading`
  const panel = `${id}-panel`
  return <section aria-labelledby={heading} data-testid="report-chart">
    <h2 id={heading}>{T.charts.heading(title)}</h2>
    <Button type="button" aria-expanded={open} aria-controls={panel} onClick={() => setOpen(!open)}>{open ? T.charts.hide : T.charts.show}</Button>
    {open ? <div id={panel} data-testid="report-chart-panel">
      <ChartContent outcome={outcome} problem={problem} onRetry={onRetry} spec={spec} />
    </div> : null}
  </section>
}

function ChartContent({ outcome, problem, onRetry, spec }: {
  readonly outcome: ViewOutcome<ReportTable> | undefined; readonly problem: string | null; readonly onRetry: () => void
  readonly spec: ReportChartSpec
}) {
  // The table's named refusal, in words (the page already announces it; this is not a second alert).
  if (problem !== null) return <p className={styles.problem} data-state="problem">{problem} {T.charts.notDrawn}</p>
  if (outcome?.type !== 'ok-single') {
    return <StateBlock state={outcome === undefined ? { kind: 'initial-loading' } : classifyOutcome(outcome) as RemoteViewState<unknown>}
      subject={T.charts.subject} onRetry={onRetry} />
  }
  const table = outcome.data
  if (table.rows.length === 0) return <StateBlock state={{ kind: 'empty-filtered' }} subject={T.charts.subject} />
  if (!spec.readable(table)) return <StateBlock state={{ kind: 'malformed-response' }} subject={T.charts.subject} onRetry={onRetry} />
  return <>
    <p className={styles.note}>{T.charts.source}</p>
    <spec.Body table={table} />
  </>
}

export interface ChartTableRow { readonly key: string; readonly label: string; readonly cells: readonly string[] }

/**
 * One drawn figure with its text equivalent: a description and a table of the very numbers drawn (the server's text, as the
 * report table and cards print it).
 */
export function ReportChartFigure({ testId, option, description, caption, headers, rows, height }: {
  readonly testId: string; readonly option: EChartOption; readonly description: string; readonly caption: string
  readonly headers: readonly string[]; readonly rows: readonly ChartTableRow[]; readonly height?: number
}) {
  return <EChart option={option} description={description} testId={testId} height={height ?? Math.max(160, 64 + rows.length * 40)}>
    <p>{description}</p>
    <table>
      <caption>{caption}</caption>
      <thead><tr>{headers.map((header) => <th key={header} scope="col">{header}</th>)}</tr></thead>
      <tbody>{rows.map((row) => <tr key={row.key} data-chart-row={row.key}>
        <th scope="row">{row.label}</th>
        {row.cells.map((cell, index) => <td key={index}>{cell}</td>)}
      </tr>)}</tbody>
    </table>
  </EChart>
}

/** A keyboard-reachable choice between figures that are never drawn together (units, currencies). Hidden for one choice. */
export function ChartPicker({ label, choices, value, onChange }: {
  readonly label: string; readonly choices: readonly { readonly value: string; readonly text: string }[]; readonly value: string
  readonly onChange: (value: string) => void
}) {
  if (choices.length < 2) return null
  return <label className={styles.actions}>
    <span>{label}</span>
    <select value={value} onChange={(event) => onChange(event.target.value)}>
      {choices.map((choice) => <option key={choice.value} value={choice.value}>{choice.text}</option>)}
    </select>
  </label>
}
