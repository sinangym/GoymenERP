import { useEffect, useRef, useState } from 'react'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { resendWaiting, type WaitingCandidate, type WaitingLine, type WaitingResult } from './waitingResend'
import styles from './SalesPool.module.css'

const T = {
  action: 'Bekleyenleri yeniden gönder',
  note: 'Yalnız bu listede yüklenmiş kesinleşmiş faturalardan Finans kabulü bekleyenler, tek tek gönderilir; ikinci kayıt oluşmaz.',
  running: 'Gönderiliyor…',
  nothing: 'Yüklenen satırlarda Finans kabulü bekleyen fatura yok.',
  admitted: 'Finans kabul etti.',
  waiting: 'Finans kabulü hâlâ bekliyor.',
  refused: 'Gönderilemedi; faturayı açıp kontrol edin.',
  unknown: 'Sonuç alınamadı; yeniden basınca aynı işlem tekrar gönderilir.',
  unread: 'Fatura okunamadı; gönderilmedi.',
} as const

function resultText(result: WaitingResult): string {
  if (result.kind === 'waiting') return result.reason === null ? T.waiting : `${T.waiting} ${result.reason}`
  return T[result.kind]
}

export function SalesInvoiceWaitingResend({ candidates, companyId, onDone }: {
  readonly candidates: readonly WaitingCandidate[]
  readonly companyId: string
  readonly onDone: () => void
}) {
  const boundary = useAuthBoundary()
  const [running, setRunning] = useState(false)
  const [lines, setLines] = useState<readonly WaitingLine[] | null>(null)
  const keys = useRef(new Map<string, string>())
  const busy = useRef(false)
  const alive = useRef(true)

  useEffect(() => {
    alive.current = true
    return () => {
      alive.current = false
    }
  }, [])

  async function run() {
    if (busy.current) return
    busy.current = true
    setRunning(true)
    setLines([])
    const security = boundary.capture()
    const sent: WaitingLine[] = []
    const { denied } = await resendWaiting(candidates, companyId, keys.current, (line) => {
      sent.push(line)
      if (alive.current) setLines([...sent])
    }, () => alive.current)
    busy.current = false
    if (denied !== null) boundary.report(denied as 401 | 403, security)
    if (!alive.current) return
    setRunning(false)
    if (sent.length > 0) onDone()
  }

  return (
    <section className={styles.section} aria-label={T.action}>
      <div className={styles.actions}>
        <Button type="button" variant="secondary" disabled={running || candidates.length === 0} onClick={() => void run()}>
          {T.action}
        </Button>
      </div>
      <p className={styles.muted}>{T.note}</p>
      <div role="status">
        {running ? <p>{T.running}</p> : lines !== null && lines.length === 0 ? <p>{T.nothing}</p> : null}
        {lines === null || lines.length === 0 ? null : (
          <ul>
            {lines.map((line) => (
              <li key={line.id}>{line.documentNo}: {resultText(line.result)}</li>
            ))}
          </ul>
        )}
      </div>
    </section>
  )
}
