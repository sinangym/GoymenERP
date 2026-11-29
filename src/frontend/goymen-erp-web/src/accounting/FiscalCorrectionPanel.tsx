import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useSearchParams } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { financePolicyShape as S } from '../settings/financePolicyContract'
import { ACCOUNTING_CAPABILITY as C } from './capabilities'
import { NormalJournalApprovalPeriod } from './NormalJournalApprovalPeriod'
import { acceptsCorrectionCommand, correctionCandidateKey, correctionSelection, fetchCorrectionCandidates, fetchCorrectionPage, fetchCorrection, previewCorrection, sendCorrection, type CorrectionCommand, type CorrectionSelection, type CorrectionSource, type FiscalCorrection } from './fiscalCorrectionApi'
import { FISCAL_CORRECTION_TEXT as T } from './fiscalCorrectionText'
import styles from './Accounting.module.css'

/** The native human-only correction form; no source value or currency arithmetic is performed here. */
export function FiscalCorrectionPanel() {
 const shell=useShellState(), context=contextKey(shell)
 const prepare=hasCapability(shell,C.fiscalClassificationsManage), approve=hasCapability(shell,C.normalDraftApprove)
 if(context===null||shell.activeContext?.scopeMode!=='single'||!shell.activeContext.companyId||(!prepare&&!approve)) return null
 const namespace=contextKeyString(context)
 return <Correction key={JSON.stringify([namespace,shell.sessionBinding,shell.sessionEpoch,shell.requestFenceGeneration,shell.routeEntryGeneration,prepare,approve])} namespace={namespace} company={shell.activeContext.companyId} prepare={prepare} approve={approve}/>
}
function Evidence({source}:{readonly source:CorrectionSource}) {
 return <dl><dt>{T.original}</dt><dd>{source.sourceNet}</dd><dt>{T.selected}</dt><dd>{source.selectedValue}</dd>
 <dt>{T.quantity}</dt><dd>{source.selectedQuantity} / {source.sourceQuantity}</dd><dt>{T.prior}</dt><dd>{source.previouslyCorrectedQuantity} / {source.previouslyCorrectedValue}</dd>
 {source.origin ? <><dt>{T.origin}</dt><dd>{T.purposes[source.origin.selection.purpose as keyof typeof T.purposes]} · {source.origin.quantity} / {source.origin.net}</dd>
 <dt>{T.originPrior}</dt><dd>{source.origin.previouslyCorrectedQuantity} / {source.origin.previouslyCorrectedValue}</dd></> : null}
 <dt>{T.currency}</dt><dd className={styles.mono}>{source.currencyId}</dd><dt>{T.from}</dt><dd className={styles.mono}>{source.currentAccountId}</dd><dt>{T.to}</dt><dd className={styles.mono}>{source.targetAccountId}</dd></dl>
}
function Correction({namespace,company,prepare,approve}:{readonly namespace:string;readonly company:string;readonly prepare:boolean;readonly approve:boolean}) {
 const shell=useShellState(), boundary=useAuthBoundary(), [params]=useSearchParams()
 const securityKey=JSON.stringify([shell.sessionBinding,shell.sessionEpoch,shell.requestFenceGeneration])
 const [sourceOffset,setSourceOffset]=useState(0),[pendingOffset,setPendingOffset]=useState(0),[chosen,setChosen]=useState(''),[quantity,setQuantity]=useState('')
 const [selection,setSelection]=useState<CorrectionSelection|null>(null),[date,setDate]=useState(''),[period,setPeriod]=useState(''),[reason,setReason]=useState(''),[decisionReason,setDecisionReason]=useState(''),[invalid,setInvalid]=useState(false)
 const attempt=useScopedCommandAttempt<CorrectionCommand,FiscalCorrection>('accounting-fiscal-correction',(body,key)=>{const captured=boundary.capture();return sendCorrection(company,body,key,status=>boundary.report(status,captured))},acceptsCorrectionCommand)
 const frozen=attempt.status.kind==='busy'||attempt.hasPendingRetry
 const read=async<T,>(request:()=>Promise<T>)=>{const captured=boundary.capture();const result=await request(); if(typeof result==='object'&&result!==null&&'type'in result&&result.type==='http'&&'status'in result&&typeof result.status==='number') boundary.report(result.status,captured);return result}
 const candidates=useQuery({queryKey:[namespace,securityKey,shell.routeEntryGeneration,'correction-sources',sourceOffset],enabled:prepare,retry:false,gcTime:0,queryFn:({signal})=>read(()=>fetchCorrectionCandidates(company,sourceOffset,signal))})
 const pending=useQuery({queryKey:[namespace,securityKey,shell.routeEntryGeneration,'correction-pending',pendingOffset],enabled:approve,retry:false,gcTime:0,queryFn:({signal})=>read(()=>fetchCorrectionPage(company,pendingOffset,signal))})
 const id=params.get('duzeltme'), directId=approve&&S.guid(id)?id:null
 const direct=useQuery({queryKey:[namespace,securityKey,shell.routeEntryGeneration,'correction-detail',directId],enabled:directId!==null,retry:false,gcTime:0,queryFn:({signal})=>read(()=>fetchCorrection(company,directId!,signal))})
 const preview=useQuery({queryKey:[namespace,securityKey,shell.routeEntryGeneration,'correction-preview',selection],enabled:prepare&&selection!==null,retry:false,gcTime:0,queryFn:({signal})=>read(()=>previewCorrection(company,selection!,signal))})
 const rows=candidates.data?.type==='ok-single'?candidates.data.data:null
 const candidate=rows?.items.find(x=>correctionCandidateKey(x)===chosen)
 const prepared=selection!==null&&preview.data?.type==='ok-single'?preview.data.data:null
 const pendingPage=pending.data?.type==='ok-single'?pending.data.data:null
 const directRow=direct.data?.type==='ok-single'?direct.data.data:null
 const shown=directRow===null?pendingPage?.items??[]:[directRow,...(pendingPage?.items??[]).filter(x=>x.proposalId!==directRow.proposalId)]
 const resetPreview=()=>{setSelection(null);setPeriod('');setInvalid(false)}
 const sourceState=candidates.data===undefined?{kind:'initial-loading' as const}:classifyOutcome(candidates.data)
 const pendingState=pending.data===undefined?{kind:'initial-loading' as const}:classifyOutcome(pending.data)
 const submit=()=>{if(frozen||prepared===null||selection===null||!period||!S.date(date)||!reason.trim()){setInvalid(true);return}
  void attempt.run({action:'propose',id:null,body:{proposalId:crypto.randomUUID(),selection,expectedPreparationVersion:prepared.preparationVersion,periodId:period,accountingDate:date,reason:reason.trim()}})}
 const decide=(row:FiscalCorrection,approveDecision:boolean)=>{if(frozen||row.status!=='Pending'||row.preparedBy.toLowerCase()===shell.activeContext?.userId.toLowerCase()||!decisionReason.trim())return
  void attempt.run({action:'decide',id:row.proposalId,body:{expectedVersion:row.version,approve:approveDecision,reason:decisionReason.trim()}})}
 return <section aria-labelledby="fiscal-correction-title"><h2 id="fiscal-correction-title">{T.title}</h2><p>{T.scope}</p><p>{T.external}</p>
 {prepare?<section aria-label={T.candidates}><h3>{T.candidates}</h3><button type="button" disabled={frozen} onClick={()=>{resetPreview();void candidates.refetch()}}>{T.refresh}</button>
 {rows===null?<StateBlock state={sourceState} subject={T.candidates}/>:<><ul>{rows.items.map(row=><li key={correctionCandidateKey(row)}>{row.invoiceNumber??row.sourceId} / {row.sourceLineNumber} · {row.sourceQuantity} · {T.purposes[row.currentPurpose as keyof typeof T.purposes]}
 <button type="button" disabled={frozen} onClick={()=>{setChosen(correctionCandidateKey(row));setQuantity('');resetPreview()}}>{T.select}</button></li>)}</ul>{rows.items.length===0?<p>{T.empty}</p>:null}
 {sourceOffset>0?<button type="button" disabled={frozen} onClick={()=>{setChosen('');resetPreview();setSourceOffset(0)}}>{T.first}</button>:null}
 {rows.nextOffset===null?null:<button type="button" disabled={frozen} onClick={()=>{setChosen('');resetPreview();setSourceOffset(rows.nextOffset!)}}>{T.next}</button>}</>}
 {candidate===undefined?null:<div><p>{T.unit}: {candidate.unitId}</p><label>{T.quantity}<input value={quantity} inputMode="decimal" disabled={frozen} onChange={e=>{setQuantity(e.target.value);resetPreview()}}/></label>
 <button type="button" disabled={frozen} onClick={()=>{const next=correctionSelection(candidate,quantity);setInvalid(next===null);setSelection(next)}}>{T.preview}</button></div>}
 {selection===null?null:prepared===null?<StateBlock state={preview.data===undefined?{kind:'initial-loading'}:classifyOutcome(preview.data)} subject={T.title}/>:<form onSubmit={e=>{e.preventDefault();submit()}}>
 <Evidence source={prepared}/><label>{T.date}<input type="date" value={date} disabled={frozen} onChange={e=>{setDate(e.target.value);setPeriod('')}}/></label>
 {S.date(date)?<NormalJournalApprovalPeriod key={date} namespace={namespace} companyId={company} accountingDate={date} value={period} onChange={setPeriod} disabled={frozen} reloadToken={shell.sessionEpoch} autoSelect={false}/>:null}
 <label>{T.reason}<textarea maxLength={500} value={reason} disabled={frozen} onChange={e=>setReason(e.target.value)}/></label><button type="submit" disabled={frozen}>{T.propose}</button></form>}
 </section>:null}
 {approve?<section aria-label={T.pending}><h3>{T.pending}</h3><button type="button" disabled={frozen} onClick={()=>{void pending.refetch();if(directId!==null)void direct.refetch()}}>{T.refresh}</button>
 {directId!==null&&directRow===null?<StateBlock state={direct.data===undefined?{kind:'initial-loading'}:classifyOutcome(direct.data)} subject={T.pending}/>:null}
 {pendingPage===null?<StateBlock state={pendingState} subject={T.pending}/>:shown.length===0?<p>{T.empty}</p>:null}
 {shown.map(row=><article key={row.proposalId}><h4>{T.statuses[row.status]} · {row.proposalId.slice(0,8)}</h4><Evidence source={row.source}/><p>{row.reason}</p>
 {row.status==='Pending'?row.preparedBy.toLowerCase()===shell.activeContext?.userId.toLowerCase()?<p>{T.own}</p>:<><label>{T.decisionReason}<textarea value={decisionReason} maxLength={500} disabled={frozen} onChange={e=>setDecisionReason(e.target.value)}/></label>
 <button type="button" disabled={frozen||!decisionReason.trim()} onClick={()=>decide(row,true)}>{T.approve}</button><button type="button" disabled={frozen||!decisionReason.trim()} onClick={()=>decide(row,false)}>{T.reject}</button></>:<p>{row.status==='Approved'?T.external:row.decisionReason}</p>}</article>)}
 {pendingOffset>0?<button type="button" disabled={frozen} onClick={()=>setPendingOffset(0)}>{T.first}</button>:null}{pendingPage?.nextOffset==null?null:<button type="button" disabled={frozen} onClick={()=>setPendingOffset(pendingPage.nextOffset!)}>{T.next}</button>}
 </section>:null}
 {invalid?<p role="alert">{T.invalid}</p>:null}
 {attempt.status.kind==='unknown'?<div role="alert"><p>{T.unknown}</p><button type="button" onClick={()=>void attempt.retry()}>{T.retry}</button></div>:null}
 {attempt.status.kind==='refused'?<p role="alert">{T.refused} ({attempt.status.status})</p>:null}
 {attempt.status.kind==='applied'?<p role="status">{T.done} {attempt.status.data.proposalId}</p>:null}
 </section>
}
