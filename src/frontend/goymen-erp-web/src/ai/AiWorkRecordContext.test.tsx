import { act, cleanup, render, screen } from '@testing-library/react'
import { useLayoutEffect } from 'react'
import { afterEach, describe, expect, it } from 'vitest'
import { AiWorkRecordPublication, AiWorkRecordScope } from './AiWorkRecordContext'
import { useAiWorkRecordContext, workRecordRoute, type AiWorkRecordProof } from './aiWorkRecordContextState'

const companyId = 'aaaaaaaa-0000-4000-8000-000000000001'
const itemId = 'cccccccc-0000-4000-8000-000000000002'
const proof: AiWorkRecordProof = { companyId, kind: 'finance.cash-account.v1', itemId, sourceVersion: '9007199254740993' }
const path = `/onaylarim/${proof.kind}/${itemId}`
function Probe() {
  const value = useAiWorkRecordContext()
  return <output>{JSON.stringify({ work: value?.isWorkRoute, context: value?.screen?.context ?? null })}</output>
}
afterEach(cleanup)
const read = () => JSON.parse(screen.getByRole('status').textContent!)

describe('native Work preview scoped publication', () => {
  it('binds the actual owner kind, ID and lossless version, then clears on preview loss', () => {
    const view = render(<AiWorkRecordScope pathname={path} companyId={companyId} allowed><AiWorkRecordPublication {...proof}/><Probe/></AiWorkRecordScope>)
    expect(read()).toEqual({ work: true, context: { targetKind: 'work.approval', targetId: itemId,
      workApproval: { kind: proof.kind, expectedOwnerVersion: proof.sourceVersion } } })
    view.rerender(<AiWorkRecordScope pathname={path} companyId={companyId} allowed><Probe/></AiWorkRecordScope>)
    expect(read()).toEqual({ work: true, context: null })
  })
  it('never releases a foreign company, record, route or revoked capability publication', () => {
    const view = render(<AiWorkRecordScope pathname={path} companyId={companyId} allowed><AiWorkRecordPublication {...proof}/><Probe/></AiWorkRecordScope>)
    for (const props of [
      { pathname: path, companyId: 'bbbbbbbb-0000-4000-8000-000000000001', allowed: true },
      { pathname: path.replace(itemId, 'dddddddd-0000-4000-8000-000000000001'), companyId, allowed: true },
      { pathname: '/onaylarim/kuyruk', companyId, allowed: true },
      { pathname: path, companyId, allowed: false },
    ]) {
      view.rerender(<AiWorkRecordScope {...props}><AiWorkRecordPublication {...proof}/><Probe/></AiWorkRecordScope>)
      expect(read().context).toBeNull()
    }
  })
  it('drops old actor/session/route-entry publication on scope change before a replacement preview', () => {
    const view = render(<AiWorkRecordScope scopeKey="actor-a/session-a/entry-1" pathname={path} companyId={companyId} allowed><AiWorkRecordPublication {...proof}/><Probe/></AiWorkRecordScope>)
    expect(read().context).not.toBeNull()
    view.rerender(<AiWorkRecordScope scopeKey="actor-b/session-b/entry-2" pathname={path} companyId={companyId} allowed><Probe/></AiWorkRecordScope>)
    expect(read().context).toBeNull()
  })
  it('late cleanup of an old preview cannot clear a newer source-version lease', () => {
    let register: NonNullable<ReturnType<typeof useAiWorkRecordContext>>['register'] | undefined
    function Capture() {
      const currentRegister = useAiWorkRecordContext()!.register
      useLayoutEffect(() => { register = currentRegister }, [currentRegister])
      return <Probe/>
    }
    render(<AiWorkRecordScope pathname={path} companyId={companyId} allowed><Capture/></AiWorkRecordScope>)
    let oldCleanup: () => void = () => {}
    act(() => { oldCleanup = register!(proof) })
    act(() => { register!({ ...proof, sourceVersion: '9007199254740994' }) })
    act(() => { oldCleanup() })
    expect(read().context.workApproval.expectedOwnerVersion).toBe('9007199254740994')
  })
  it('recognizes native detail references only, without inventing context on list/workspace/unknown paths', () => {
    expect(workRecordRoute(path)).toEqual({ kind: proof.kind, itemId })
    for (const route of ['/onaylarim', '/onaylarim/kuyruk', '/onaylarim/bilinmeyen.v1/' + itemId, path + '/extra', path.replace(itemId, '00000000-0000-0000-0000-000000000000')])
      expect(workRecordRoute(route)).toBeNull()
  })
})
