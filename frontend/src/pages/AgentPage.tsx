import { ArrowRight, Award, Bot, Building2, CheckCircle2, LoaderCircle, Search, Sparkles } from 'lucide-react'
import { useState } from 'react'
import { api } from '../api'
import type { AgentResponse, DemoUser } from '../types'

const intentName:Record<string,string>={search_contractor:'Поиск подрядчика',create_tz:'Подготовка ТЗ',create_order:'Подготовка заявки',search_service:'Поиск услуги'}
const percent=(score:number)=>`${Math.round(Number(score||0)*100)}%`

export function AgentPage({user,onCreateTz,onOpenDraft}:{user:DemoUser;onCreateTz:(templateId?:string,fields?:Record<string,unknown>)=>void;onOpenDraft:(id:string)=>void}){
 const[query,setQuery]=useState('Мне нужен подрядчик для лабораторного исследования образца нефти.')
 const[result,setResult]=useState<AgentResponse|null>(null)
 const[loading,setLoading]=useState(false)
 const[error,setError]=useState('')
 const[draftId,setDraftId]=useState<string|undefined>()
 const[selectedCompanyId,setSelectedCompanyId]=useState('')
 const[savingCompany,setSavingCompany]=useState(false)

 async function send(){
  if(!query.trim())return
  setLoading(true);setError('');setDraftId(undefined);setSelectedCompanyId('')
  try{
   const r=await api.agent(query,user.user_id)
   setResult(r)
   if(r.recommended_template_id){
    const payload={
     ...(r.recommended_fields||{}),
     ai_request:query.trim(),
     ai_answer:r.answer,
     ai_top_companies:(r.companies||[]).slice(0,3).map(c=>({company_id:c.company_id,name:c.name,score:c.score,review_average:c.review_average,review_count:c.review_count}))
    }
    const title=query.trim().length>72?query.trim().slice(0,69)+'…':query.trim()
    const d=await api.createDraft({title,template_id:r.recommended_template_id,payload,user_id:user.user_id,contractor_company_id:null,planned_amount:null})
    setDraftId(d.id)
   }
  }catch(e:any){setError(e.message)}finally{setLoading(false)}
 }

 async function chooseCompany(companyId:string){
  setSelectedCompanyId(companyId)
  if(!draftId)return
  setSavingCompany(true)
  try{
   await api.updateDraft(draftId,{user_id:user.user_id,contractor_company_id:companyId})
  }catch(e:any){setError(e.message)}finally{setSavingCompany(false)}
 }

 function openConstructor(){
  if(draftId){onOpenDraft(draftId);return}
  if(result)onCreateTz(result.recommended_template_id,{...(result.recommended_fields||{}),selected_contractor_company_id:selectedCompanyId||undefined})
 }

 const top=result?.top_contractor||result?.companies?.[0]
 return <>
  <header className="page-header compact"><div><span className="eyebrow">Интеллектуальный поиск</span><h1>ИИ-помощник</h1><p>Подбор услуг, подрядчиков и технического задания.</p></div></header>
  <div className="agent-layout">
   <section className="chat-panel">
    <div className="assistant-message"><div className="avatar"><Bot size={20}/></div><div><b>Помощник ПРОСТОР</b><p>Опишите задачу.</p></div></div>
    <div className="query-box"><textarea value={query} onChange={e=>setQuery(e.target.value)} rows={4}/><button className="primary-btn" onClick={send} disabled={loading}>{loading?<><LoaderCircle className="spin" size={18}/> Анализирую</>:<><Sparkles size={18}/> Найти решение</>}</button></div>
    {error&&<div className="error-box">{error}</div>}
    {result&&<div className="assistant-message result"><div className="avatar"><Bot size={20}/></div><div><b>Рекомендация</b><p className="answer-text">{result.answer}</p><div className="answer-meta"><span>{result.ollama_used?'Локальная ИИ-модель':'Резервный алгоритм'}</span><span>{intentName[result.intent]||'Анализ запроса'}</span>{draftId&&<span>Сохранено в черновиках</span>}</div></div></div>}
    {top&&<div className="top-contractor-card"><div className="top-contractor-head"><span className="top-badge"><Award size={16}/> Лучший результат</span><strong>{top.name}</strong><span className="top-score">{percent(top.score)}</span></div><p>{result?.contractor_explanation||top.reason}</p><div className="ranking-formula"><b>Почему он первый</b><span><CheckCircle2 size={14}/> 40% — покрытие услуг</span><span><CheckCircle2 size={14}/> 25% — отзывы заказчиков</span><span><CheckCircle2 size={14}/> 20% — договорный и исторический опыт</span><span><CheckCircle2 size={14}/> 10% — количество отзывов · 5% — полное покрытие</span></div><div className="ranking-metrics"><span>Отзывы <b>{top.review_count ? `${Number(top.review_average||0).toFixed(1)}/5 · ${top.review_count}` : 'нет'}</b></span><span>Договоров <b>{top.contract_count??0}</b></span><span>Исторических работ <b>{top.historical_work_count??0}</b></span><span>Покрытие <b>{top.coverage_percent??0}%</b></span></div>{top.reviews&&top.reviews.length>0&&<div className="contractor-reviews">{top.reviews.map((r,i)=><div key={i}><b>{Number(r.rating).toFixed(0)}/5 · {r.author_name}</b><span>{r.comment}</span></div>)}</div>}</div>}
   </section>
   <aside className="results-panel">{!result?<div className="empty-state"><Search size={36}/><b>Результаты появятся здесь</b></div>:<>
    <div className="result-section"><h3>Топ-3 подходящих результатов</h3>{result.products.slice(0,3).map((p,i)=><div className={i===0?'match-card best':'match-card'} key={p.product_id}><div><b>{p.product_name}</b><small>{p.kind_label ? `${p.kind_label}${p.parent_name&&p.parent_name!==p.product_name?` · ${p.parent_name}`:''}`:p.reason}</small></div><span>{percent(p.score)}</span></div>)}</div>
    <div className="result-section"><h3>Выберите подрядчика</h3><div className="contractor-choice-list">{result.companies.slice(0,3).map((c,i)=>{
      const selected=selectedCompanyId===c.company_id
      return <button type="button" className={selected?'contractor-choice selected':'contractor-choice'} key={c.company_id} onClick={()=>chooseCompany(c.company_id)} disabled={savingCompany}>
       <div className="company-rank">{i+1}</div><div className="company-icon"><Building2 size={18}/></div><div className="contractor-choice-main"><b>{c.name}</b><small>{c.review_count?`${Number(c.review_average||0).toFixed(1)}/5 · ${c.review_count} отзывов`:'Отзывов пока нет'} · {c.coverage_percent??0}% покрытия</small></div><span className="rating">{percent(c.score)}</span><span className="choice-radio">{selected?'Выбрано':'Выбрать'}</span>
      </button>
    })}</div></div>
    <div className="result-section"><h3>Аналогичные работы</h3>{result.similar_works.slice(0,3).map(w=><div className="work-row" key={w.calc_id}><b>{w.calc_name}</b><small>{w.company_name||'Исторический расчёт'} · этапов: {w.stage_count}</small></div>)}</div>
    <button className="primary-btn full" onClick={openConstructor} disabled={result.companies.length>0&&!selectedCompanyId}>{selectedCompanyId?'Перейти в конструктор ТЗ':'Выберите подрядчика'} <ArrowRight size={18}/></button>
   </>}</aside>
  </div>
 </>
}
