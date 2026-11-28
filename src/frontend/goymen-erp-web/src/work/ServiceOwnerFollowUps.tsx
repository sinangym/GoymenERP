import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { readJson } from '../settings/discountLimitApi'
import { isPurchasingGuid as guid,isPurchasingVersion as version } from '../purchasing/contract'
import { invoiceQuantity } from '../purchasing/incomingInvoiceContract'
import { PURCHASING_CAPABILITY as C } from '../purchasing/capabilities'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { hasCapability } from '../shell/shellState'
import { hasExactKeys } from '../finance/wireShape'
import { Button } from '../ui/Button'
export const SERVICE_FOLLOW_UP_TEXT={heading:'Hizmet kabul kontrolü bekleyenler',scope:'Şirket kapsamındaki yetkinizle gösterilir. İlgili bölüm yetkilisinin gerçek ataması insan tarafından yapılır; bu liste ek onay veya ödeme işi oluşturmaz.',empty:'Bu sayfada bekleyen hizmet kontrolü yok.',open:'Gerçek hizmet kabulünü kontrol et',next:'Sonraki kaynak sayfası',refresh:'Yenile'} as const
interface Item{readonly acceptanceId:string;readonly acceptanceLineId:string;readonly acceptanceVersion:string;readonly serviceTypeId:string;readonly serviceTypeVersion:string;readonly unitId:string;readonly quantity:string;readonly occurredAtUtc:string}
interface Page{readonly companyId:string;readonly items:readonly Item[];readonly nextCursor:string|null}
const object=(v:unknown):v is Record<string,unknown>=>typeof v==='object'&&v!==null&&!Array.isArray(v)
export function decodeServiceFollowUps(v:unknown,company:string):Page|null{
 if(!object(v)||!hasExactKeys(v,['companyId','items','nextCursor'])||v.companyId!==company||!Array.isArray(v.items)||v.items.length>20
  ||v.nextCursor!==null&&(typeof v.nextCursor!=='string'||v.nextCursor.length===0||v.nextCursor.length>2048||!/^(?:[A-Za-z0-9+/]{4})*(?:[A-Za-z0-9+/]{2}==|[A-Za-z0-9+/]{3}=)?$/.test(v.nextCursor)))return null
 for(const item of v.items)if(!object(item)||!hasExactKeys(item,['acceptanceId','acceptanceLineId','acceptanceVersion','serviceTypeId','serviceTypeVersion','unitId','quantity','occurredAtUtc'])
  ||!['acceptanceId','acceptanceLineId','serviceTypeId','unitId'].every(k=>guid(item[k]))||!version(item.acceptanceVersion)||!version(item.serviceTypeVersion)||!invoiceQuantity(item.quantity)
  ||typeof item.occurredAtUtc!=='string'||!/(?:Z|\+00:00)$/.test(item.occurredAtUtc)||!Number.isFinite(Date.parse(item.occurredAtUtc)))return null
 if(new Set(v.items.map(item=>`${item.acceptanceId}:${item.acceptanceLineId}`.toLowerCase())).size!==v.items.length)return null
 return v as unknown as Page
}
export function ServiceOwnerFollowUps({companyId,namespace,generation}:{readonly companyId:string;readonly namespace:string;readonly generation:number}){
 const shell=useShellState()
 return hasCapability(shell,C.unorderedServiceControlDecide)?<FollowUps companyId={companyId} namespace={namespace} generation={generation}/>:null
}
function FollowUps({companyId,namespace,generation}:{readonly companyId:string;readonly namespace:string;readonly generation:number}){
 const boundary=useAuthBoundary(),[cursor,setCursor]=useState<string|null>(null)
 const query=useQuery({queryKey:[namespace,generation,'service-owner-follow-ups',cursor],retry:false,staleTime:0,gcTime:0,queryFn:async({signal})=>{
  const auth=boundary.capture(),result=await readJson(`/work/owner-service-follow-ups${cursor===null?'':`?cursor=${encodeURIComponent(cursor)}`}`,companyId,v=>decodeServiceFollowUps(v,companyId),signal)
  if(result.type==='http'&&(result.status===401||result.status===403))boundary.report(result.status,auth);return result
 }})
 const result=!query.isFetching&&query.isFetchedAfterMount?query.data:undefined,page=result?.type==='ok-single'?result.data:null,T=SERVICE_FOLLOW_UP_TEXT
 return <section aria-label={T.heading}><h2>{T.heading}</h2><p>{T.scope}</p>{result===undefined?<StateBlock subject={T.heading} state={{kind:'initial-loading'}}/>:page===null?<StateBlock subject={T.heading} state={classifyOutcome(result)}/>:page.items.length===0?<p>{T.empty}</p>:<ul>{page.items.map(item=><li key={`${item.acceptanceId}:${item.acceptanceLineId}`}><p>{item.quantity}</p><Link to={`/satinalma/hizmet-kabul-kontrolu?acceptanceId=${item.acceptanceId}&lineId=${item.acceptanceLineId}&version=${item.acceptanceVersion}`}>{T.open}</Link></li>)}</ul>}
 {page?.nextCursor==null?null:<Button type="button" disabled={query.isFetching} onClick={()=>setCursor(page.nextCursor)}>{T.next}</Button>}<Button type="button" disabled={query.isFetching} onClick={()=>{if(cursor!==null)setCursor(null);else void query.refetch()}}>{T.refresh}</Button></section>
}
