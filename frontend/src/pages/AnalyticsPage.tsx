import { useEffect, useState } from 'react'
import { api } from '../api'
import { StatCard } from '../components/StatCard'
import type { DemoUser } from '../types'

const statusName:Record<string,string>={draft:'Черновик',submitted:'Отправлено',accepted:'Принято',revision_requested:'Доработка',rejected:'Отклонено',completed:'Завершено'}
const actionName:Record<string,string>={CREATE_TZ:'Создано ТЗ',UPDATE_TZ:'Изменено ТЗ',SUBMIT_TZ:'Отправлено ТЗ',ADD_CONTRACTOR_REVIEW:'Добавлен отзыв',UPDATE_PROFILE:'Изменён профиль',VIEW_TZ:'Открыто ТЗ',CHANGE_STATUS:'Изменён статус'}
export function AnalyticsPage({user}:{user:DemoUser}){
 const[d,setD]=useState<any>(null);const[e,setE]=useState('');useEffect(()=>{api.analytics(user.user_id).then(setD).catch(x=>setE(x.message))},[user.user_id]);
 return <><header className="page-header compact"><div><span className="eyebrow">Фактические данные</span><h1>Аналитика</h1></div></header>{e&&<div className="error-box">{e}</div>}{!d&&!e?<div className="loading">Загрузка…</div>:d&&<>
  <div className="stats-grid admin-real-stats"><StatCard label="Пользователи" value={d.users}/><StatCard label="Компании" value={d.companies}/><StatCard label="Созданные ТЗ" value={d.drafts}/><StatCard label="Отправлено" value={d.submitted}/><StatCard label="Завершено" value={d.completed}/><StatCard label="Отзывы" value={d.reviews}/><StatCard label="Средняя готовность" value={`${d.avg_readiness}%`}/><StatCard label="Плановая сумма" value={`${Number(d.planned_total||0).toLocaleString('ru-RU')} ₽`}/><StatCard label="Запросы к ИИ" value={d.ai_requests}/></div>
  <div className="analytics-grid"><section className="chart-card"><h3>Состояния ТЗ</h3>{d.statuses.map((x:any)=><div className="rank-row" key={x.status}><b>{statusName[x.status]||x.status}</b><strong>{x.n}</strong></div>)}</section><section className="chart-card"><h3>Подрядчики</h3>{d.top_companies.map((x:any)=><div className="rank-row" key={x.company_id}><b>{x.name}</b><span>{Number(x.rating||0).toFixed(1)}/5</span><strong>{x.completed}/{x.tasks}</strong></div>)}</section></div>
  <div className="analytics-grid"><section className="chart-card"><h3>Исторические работы по продуктам</h3>{d.popular_products.map((x:any)=><div className="bar-row" key={x.product_name}><span>{x.product_name||'Без названия'}</span><div><i style={{width:`${Math.max(8,Math.min(100,x.n*8))}%`}}></i></div><b>{x.n}</b></div>)}</section><section className="chart-card"><h3>Последние действия</h3>{d.recent_activity.map((x:any,i:number)=><div className="activity-row" key={i}><b>{actionName[x.action]||x.action}</b><span>{x.display_name||'Система'}</span><small>{new Date(x.created_at).toLocaleString('ru-RU')}</small></div>)}</section></div>
 </>}</>
}
