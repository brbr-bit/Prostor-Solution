import { Download, FileText, MessageSquareText, Trash2, X } from 'lucide-react'
import { useEffect, useState } from 'react'
import { api } from '../api'
import type { DemoUser, DraftRow } from '../types'

const statusName:Record<string,string>={draft:'Черновик',submitted:'Отправлено',accepted:'Принято',revision_requested:'На доработке',rejected:'Отклонено',completed:'Завершено'}

export function DraftsPage({user,onOpen}:{user:DemoUser;onOpen:(id:string)=>void}){
 const[rows,setRows]=useState<DraftRow[]>([]);const[err,setErr]=useState('')
 const[reviewDraft,setReviewDraft]=useState<DraftRow|null>(null);const[ratings,setRatings]=useState({quality_rating:5,timeliness_rating:5,communication_rating:5,price_rating:5});const[comment,setComment]=useState('');const[reviewBusy,setReviewBusy]=useState(false)
 async function load(){try{setRows(await api.drafts(user.user_id));setErr('')}catch(e:any){setErr(e.message)}}
 useEffect(()=>{load()},[user.user_id])
 async function del(id:string){if(!confirm('Удалить ТЗ?'))return;try{await api.deleteDraft(id,user.user_id);load()}catch(e:any){alert(e.message)}}
 async function sendReview(){if(!reviewDraft)return;setReviewBusy(true);try{await api.addReview(reviewDraft.id,user.user_id,ratings,comment);setReviewDraft(null);setComment('');setRatings({quality_rating:5,timeliness_rating:5,communication_rating:5,price_rating:5});await load();alert('Отзыв сохранён.')}catch(e:any){alert(e.message)}finally{setReviewBusy(false)}}
 const title=user.role==='contractor'?'Входящие ТЗ':user.role==='admin'?'Все ТЗ и заявки':'Мои ТЗ и заявки'
 return <>
  <header className="page-header compact"><div><span className="eyebrow">Рабочее пространство</span><h1>{title}</h1></div></header>
  {err&&<div className="error-box">{err}</div>}
  <section className="table-card">{rows.length===0?<div className="empty-state"><FileText size={38}/><b>ТЗ пока нет</b></div>:<table><thead><tr><th>Документ</th><th>Тип</th>{user.role==='admin'&&<th>Заказчик</th>}<th>Подрядчик</th><th>Плановая сумма</th><th>Готовность</th><th>Статус</th><th></th></tr></thead><tbody>{rows.map(r=><tr key={r.id}><td><button className="link-btn" onClick={()=>onOpen(r.id)}><b>{r.title}</b></button><small className="row-sub">{new Date(r.updated_at).toLocaleString('ru-RU')}</small></td><td>{r.template_name}</td>{user.role==='admin'&&<td>{r.owner_name||'—'}</td>}<td>{r.contractor_name||'Не выбран'}</td><td>{r.planned_amount?`${Number(r.planned_amount).toLocaleString('ru-RU')} ₽`:'—'}</td><td><span className={r.readiness>=90?'score good':'score'}>{r.readiness}%</span></td><td><span className={`status-badge status-${r.status}`}>{statusName[r.status]||r.status}</span></td><td><div className="row-actions">{r.status!=='draft'&&<button title="Скачать пакет" onClick={()=>api.package(r.id,user.user_id)}><Download size={16}/></button>}{user.role==='customer'&&r.status==='completed'&&r.contractor_company_id&&<button title="Оставить отзыв" onClick={()=>setReviewDraft(r)}><MessageSquareText size={16}/></button>}{(user.role==='admin'||(user.role==='customer'&&r.status==='draft'))&&<button title="Удалить" onClick={()=>del(r.id)}><Trash2 size={16}/></button>}</div></td></tr>)}</tbody></table>}</section>
  {reviewDraft&&<div className="review-modal-backdrop"><div className="review-modal"><button className="review-close" onClick={()=>setReviewDraft(null)}><X size={18}/></button><h3>Отзыв о подрядчике</h3><b>{reviewDraft.contractor_name}</b><div className="review-criteria">{[
   ['quality_rating','Качество работ'],['timeliness_rating','Соблюдение сроков'],['communication_rating','Взаимодействие'],['price_rating','Соответствие стоимости']
  ].map(([key,label])=><div className="review-criterion" key={key}><span>{label}</span><div className="review-stars compact">{[1,2,3,4,5].map(n=><button type="button" key={n} className={n<=ratings[key as keyof typeof ratings]?'active':''} onClick={()=>setRatings(r=>({...r,[key]:n}))}>★</button>)}</div><b>{ratings[key as keyof typeof ratings]}/5</b></div>)}</div><textarea rows={4} value={comment} onChange={e=>setComment(e.target.value)} placeholder="Комментарий"/><button className="primary-btn full" disabled={reviewBusy} onClick={sendReview}>{reviewBusy?'Сохранение…':'Сохранить отзыв'}</button></div></div>}
 </>
}
