import { ArrowRight, BarChart3, Bot, BriefcaseBusiness, FileCheck2, FileSignature, Files, LoaderCircle, MessageSquareText, Search, ShieldCheck, Sparkles, Star, UserRound } from 'lucide-react'
import { useState } from 'react'
import { api } from '../api'
import type { AgentResponse, DemoUser, PageKey } from '../types'

const pct=(x:number)=>`${Math.round(Number(x||0)*100)}%`

export function HomePage({setPage,user,onCreateTz,onOpenDraft}:{setPage:(p:PageKey)=>void;user:DemoUser;onCreateTz:(templateId?:string,fields?:Record<string,unknown>)=>void;onOpenDraft:(id:string)=>void}){
 const[query,setQuery]=useState('');const[result,setResult]=useState<AgentResponse|null>(null);const[busy,setBusy]=useState(false);const[error,setError]=useState('');const[draftId,setDraftId]=useState<string|undefined>();const[selected,setSelected]=useState('');const[saving,setSaving]=useState(false)
 const contractor=user.role==='contractor',admin=user.role==='admin'
 async function ask(){if(!query.trim())return;setBusy(true);setError('');setResult(null);setSelected('');setDraftId(undefined);try{const r=await api.agent(query,user.user_id);setResult(r);if(r.recommended_template_id){const payload={...(r.recommended_fields||{}),ai_request:query.trim(),ai_answer:r.answer,ai_top_companies:(r.companies||[]).slice(0,3).map(c=>({company_id:c.company_id,name:c.name,score:c.score}))};const title=query.trim().length>72?query.trim().slice(0,69)+'…':query.trim();const d=await api.createDraft({title,template_id:r.recommended_template_id,payload,user_id:user.user_id,contractor_company_id:null,planned_amount:null});setDraftId(d.id)}}catch(e:any){setError(e.message)}finally{setBusy(false)}}
 async function choose(companyId:string){setSelected(companyId);if(!draftId)return;setSaving(true);try{await api.updateDraft(draftId,{user_id:user.user_id,contractor_company_id:companyId})}catch(e:any){setError(e.message)}finally{setSaving(false)}}
 function open(){if(draftId){onOpenDraft(draftId);return}if(result)onCreateTz(result.recommended_template_id,{...(result.recommended_fields||{}),selected_contractor_company_id:selected||undefined})}
 const cards=contractor?[{icon:Files,title:'Входящие ТЗ',action:()=>setPage('drafts')},{icon:UserRound,title:'Профиль',action:()=>setPage('profile')}]:admin?[{icon:BarChart3,title:'Аналитика',action:()=>setPage('analytics')},{icon:ShieldCheck,title:'Администрирование',action:()=>setPage('admin')}]:[{icon:FileCheck2,title:'Создать ТЗ',action:()=>onCreateTz()},{icon:Files,title:'Мои ТЗ',action:()=>setPage('drafts')}]
 return <div className="home-v18">
  <section className="home-v18-hero">
   <div className="home-v18-mark"><Sparkles size={18}/><span>ПРОСТОР</span></div>
   <h1>{contractor?'Рабочее пространство подрядчика':admin?'Управление системой':'Создание технического задания'}</h1>
   {!contractor&&!admin&&<p>Опишите задачу или создайте ТЗ вручную</p>}
  </section>

  {!contractor&&<section className="home-v18-assistant">
   <div className="home-v18-query">
    <Search size={20}/>
    <textarea rows={2} value={query} onChange={e=>setQuery(e.target.value)} placeholder="Например: нужны лабораторные исследования керна и PVT" onKeyDown={e=>{if(e.key==='Enter'&&!e.shiftKey){e.preventDefault();ask()}}}/>
    <button className="primary-btn home-v18-find" onClick={ask} disabled={busy}>{busy?<LoaderCircle className="spin" size={18}/>:<Bot size={18}/>} Найти</button>
   </div>
   {error&&<div className="error-box">{error}</div>}
   {result&&<div className="home-v18-result">
    {result.products.length>0&&<div className="home-v18-services">{result.products.slice(0,3).map(p=><div key={p.product_id}><b>{p.product_name}</b><span>{pct(p.score)}</span></div>)}</div>}
    {result.companies.length>0&&<div className="home-v18-contractors contractor-detailed-grid">{result.companies.slice(0,3).map((c,i)=><button key={c.company_id} type="button" className={selected===c.company_id?'selected':''} onClick={()=>choose(c.company_id)} disabled={saving}><div className="contractor-card-top"><span>{i+1}</span><b>{c.name}</b><strong>{Math.round(Number(c.score||0)*100)} / 100</strong></div><div className="contractor-rating-line"><Star size={15} fill="currentColor"/><b>{c.review_count?Number(c.review_average||0).toFixed(1):Number(c.rating||0).toFixed(1)}</b><span>из 5</span><small>{c.review_count||0} отзывов</small></div><div className="contractor-card-metrics"><small><span>Покрытие</span><b>{c.coverage_percent??0}%</b></small><small><MessageSquareText size={14}/><span>Отзывы</span><b>{c.review_count??0}</b></small><small><FileSignature size={14}/><span>Договоры</span><b>{c.contract_count??0}</b></small><small><BriefcaseBusiness size={14}/><span>Работы</span><b>{c.historical_work_count??0}</b></small></div></button>)}</div>}
    <button className="primary-btn home-v18-open" onClick={open} disabled={result.companies.length>0&&!selected}>{selected?'Перейти в ТЗ':'Выберите подрядчика'} <ArrowRight size={17}/></button>
   </div>}
  </section>}

  <section className="home-v18-actions">{cards.map((c,i)=>{const Icon=c.icon;return <button key={i} onClick={c.action}><span><Icon size={25}/></span><b>{c.title}</b><ArrowRight size={19}/></button>})}</section>
 </div>
}
