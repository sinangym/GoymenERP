import { useState } from 'react'
import { useLocation } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { Field } from '../ui/Field'
import { Button } from '../ui/Button'
import { PURCHASING_CAPABILITY as C } from './capabilities'
import { isPurchasingGuid, isPurchasingVersion } from './contract'
import { receiptIdentity } from './goodsReceiptAttempt'
import { useReceiptAdjustmentAttempt } from './useReceiptAdjustmentAttempt'
import { fetchServiceControlPreview,fetchRecordedServiceControl,recordServiceControl,type ServiceControlBinding,type ServiceControlFacts,type ServiceControlRequest } from './unorderedServiceControlApi'
import { UNORDERED_SERVICE_CONTROL_TEXT as T } from './unorderedServiceControlText'
export function UnorderedServiceControlPage(){
 const shell=useShellState(),context=contextKey(shell),location=useLocation(),query=new URLSearchParams(location.search)
 const company=shell.activeContext?.scopeMode==='single'?shell.activeContext.companyId:null,actor=shell.activeContext?.userId
 if(context===null||!company||!actor||capabilityFailClosed(shell)||!hasCapability(shell,C.unorderedServiceControlDecide))return <p role="status">{T.unavailable}</p>
 const id=query.get('acceptanceId')??'',line=query.get('lineId')??'',version=query.get('version')??''
 if(!isPurchasingGuid(id)||!isPurchasingGuid(line)||!isPurchasingVersion(version)||[...query.keys()].some(k=>!['acceptanceId','lineId','version'].includes(k))
   ||['acceptanceId','lineId','version'].some(k=>query.getAll(k).length!==1))return <p role="alert">{T.invalid}</p>
 const namespace=contextKeyString(context),binding:ServiceControlBinding={company,actor,subject:{acceptanceId:id,acceptanceLineId:line,expectedAcceptanceVersion:version,kind:1}}
 return <ServiceControl key={`${namespace}:${shell.routeEntryGeneration}:${location.search}`} binding={binding} namespace={namespace} entry={shell.routeEntryGeneration}/>
}
function ServiceControl({binding,namespace,entry}:{readonly binding:ServiceControlBinding;readonly namespace:string;readonly entry:number}){
 const boundary=useAuthBoundary(),[kind,setKind]=useState(''),[show,setShow]=useState(false),[reason,setReason]=useState(''),[invalid,setInvalid]=useState(false)
 const fence=JSON.stringify([namespace,entry,binding])
 const read=useQuery({queryKey:[fence,'service-control-recorded'],retry:false,staleTime:0,gcTime:0,queryFn:async({signal})=>{
  const auth=boundary.capture(),answer=await fetchRecordedServiceControl(binding,signal);if(answer.type==='http'&&(answer.status===401||answer.status===403))boundary.report(answer.status,auth);return answer
 }})
 const preview=useQuery({queryKey:[fence,'service-control-preview',kind,show],enabled:show&&kind==='1'&&read.data?.type==='ok-single'&&read.data.data===null,
  retry:false,staleTime:0,gcTime:0,queryFn:async({signal})=>{const auth=boundary.capture(),answer=await fetchServiceControlPreview(binding,signal);if(answer.type==='http'&&(answer.status===401||answer.status===403))boundary.report(answer.status,auth);return answer}})
 const attempt=useReceiptAdjustmentAttempt<{facts:ServiceControlFacts;request:ServiceControlRequest},ServiceControlRequest>(fence,fence,
  (payload,key)=>recordServiceControl(binding,payload.facts,payload.request,key),()=>{void read.refetch()})
 const facts=!preview.isFetching&&preview.data?.type==='ok-single'?preview.data.data:null
 const own=facts!==null&&facts.recordedBy.trim().toLowerCase()===binding.actor.trim().toLowerCase()
 const decide=(decision:1|2)=>{if(attempt.locked||facts===null||own||kind!=='1')return;const note=reason.trim();if(!note||note.length>900){setInvalid(true);return}
  setInvalid(false);attempt.submit({facts,request:{controlId:receiptIdentity(),expectedVersion:'0',subject:binding.subject,decision,reason:note}})}
 const recorded=!read.isFetching&&read.data?.type==='ok-single'?read.data.data:null
 return <section aria-label={T.heading}><h1>{T.heading}</h1><p>{T.note}</p>
  {read.isFetching?<StateBlock subject={T.heading} state={{kind:'initial-loading'}}/>:read.data?.type!=='ok-single'?<StateBlock subject={T.heading} state={classifyOutcome(read.data??{type:'malformed'})}/>:recorded!==null?<><h2>{T.retained}</h2><p>{recorded.request.decision===1?T.accepted:T.refused}</p><p>{recorded.request.reason}</p><p>{recorded.controlledBy} · {recorded.controlledAtUtc}</p></>:<>
   <Field label={T.kind}>{props=><select {...props} value={kind} disabled={attempt.locked} onChange={e=>{setKind(e.target.value);setShow(false)}}><option value="">{T.chooseKind}</option><option value="1">{T.ordinary}</option></select>}</Field><p>{T.subcontract}</p>
   <Button type="button" disabled={kind!=='1'||attempt.locked} onClick={()=>setShow(true)}>{T.preview}</Button>
   {show?preview.isFetching?<StateBlock subject={T.heading} state={{kind:'initial-loading'}}/>:facts===null?<StateBlock subject={T.heading} state={classifyOutcome(preview.data??{type:'malformed'})}/>:<>
    <dl><dt>{T.quantity}</dt><dd>{facts.quantity}</dd><dt>{T.unit}</dt><dd>{facts.unitCode}</dd><dt>{T.businessDate}</dt><dd>{facts.businessDate}</dd><dt>{T.preparer}</dt><dd>{facts.recordedBy}</dd></dl>
    <details><summary>{T.evidence}</summary><p>{facts.documentId} · {facts.documentVersion} · {facts.documentSha256}</p><p>{facts.acceptanceId} / {facts.acceptanceLineId} · {facts.acceptanceVersion}</p></details>
    {own?<p role="note">{T.maker}</p>:<><Field label={T.reason}>{props=><textarea {...props} value={reason} maxLength={900} disabled={attempt.locked} onChange={e=>setReason(e.target.value)}/>}</Field>
     {invalid?<p role="alert">{T.invalid}</p>:null}<Button type="button" disabled={attempt.locked} onClick={()=>decide(1)}>{T.accept}</Button><Button type="button" disabled={attempt.locked} onClick={()=>decide(2)}>{T.refuse}</Button></>}
   </>:null}
  </>}
  {attempt.outcome?.type==='unknown'?<div role="alert"><p>{T.unknown}</p><Button type="button" disabled={attempt.sending} onClick={attempt.retry}>{T.retry}</Button></div>:null}
  {attempt.outcome?.type==='failed'?<p role="alert">{T.failed} ({attempt.outcome.status})</p>:null}{attempt.outcome?.type==='applied'?<p role="status">{T.done}</p>:null}
 </section>
}
