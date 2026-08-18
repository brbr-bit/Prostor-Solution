import { Building2, Save, UserRound } from 'lucide-react'
import { useEffect, useState } from 'react'
import { api } from '../api'
import type { DemoUser, UserProfile } from '../types'

const empty:Partial<UserProfile>={full_name:'',position:'',department:'',phone:'',company_short_name:'',company_full_name:'',inn:'',kpp:'',ogrn:'',legal_address:'',actual_address:'',signatory_name:'',signatory_position:'',bank_details:''}

export function ProfilePage({user,onSaved}:{user:DemoUser;onSaved:()=>void}){
 const[profile,setProfile]=useState<Partial<UserProfile>>(empty);const[busy,setBusy]=useState(false);const[notice,setNotice]=useState('')
 useEffect(()=>{api.profile(user.user_id).then(x=>setProfile({...empty,...x})).catch(e=>setNotice(e.message))},[user.user_id])
 const set=(k:keyof UserProfile,v:string)=>setProfile(p=>({...p,[k]:v}))
 async function save(){setBusy(true);setNotice('');try{await api.saveProfile(user.user_id,{user_id:user.user_id,full_name:profile.full_name||null,email:profile.email||null,position:profile.position||null,department:profile.department||null,phone:profile.phone||null,company_short_name:profile.company_short_name||null,company_full_name:profile.company_full_name||null,inn:profile.inn||null,kpp:profile.kpp||null,ogrn:profile.ogrn||null,legal_address:profile.legal_address||null,actual_address:profile.actual_address||null,signatory_name:profile.signatory_name||null,signatory_position:profile.signatory_position||null,bank_details:profile.bank_details||null});setNotice('Профиль сохранён.');onSaved()}catch(e:any){setNotice(e.message)}finally{setBusy(false)}}
 return <>
  <header className="page-header compact"><div><span className="eyebrow">Профиль</span><h1>{user.role==='contractor'?'Профиль подрядчика':user.role==='admin'?'Профиль администратора':'Профиль заказчика'}</h1></div><button className="primary-btn" onClick={save} disabled={busy}><Save size={17}/>{busy?'Сохранение…':'Сохранить'}</button></header>
  {notice&&<div className="notice-box">{notice}</div>}
  <section className="profile-page-card">
   <div className="profile-section-title"><UserRound size={18}/><b>Контактные данные</b></div>
   <div className="profile-grid">
    <label><span>ФИО</span><input value={profile.full_name||''} onChange={e=>set('full_name',e.target.value)}/></label>
    <label><span>Должность</span><input value={profile.position||''} onChange={e=>set('position',e.target.value)}/></label>
    <label><span>Подразделение</span><input value={profile.department||''} onChange={e=>set('department',e.target.value)}/></label>
    <label><span>Телефон</span><input value={profile.phone||''} onChange={e=>set('phone',e.target.value)}/></label>
    <label><span>Электронная почта</span><input value={profile.email||''} onChange={e=>set('email',e.target.value)}/></label>
    <label><span>ФИО подписанта</span><input value={profile.signatory_name||''} onChange={e=>set('signatory_name',e.target.value)}/></label>
    <label><span>Должность подписанта</span><input value={profile.signatory_position||''} onChange={e=>set('signatory_position',e.target.value)}/></label>
   </div>
   <div className="profile-section-title"><Building2 size={18}/><b>Организация</b></div>
   <div className="profile-grid">
    <label><span>Краткое название компании</span><input value={profile.company_short_name||''} onChange={e=>set('company_short_name',e.target.value)}/></label>
    <label className="wide"><span>Полное название компании</span><input value={profile.company_full_name||''} onChange={e=>set('company_full_name',e.target.value)}/></label>
    <label><span>ИНН</span><input value={profile.inn||''} onChange={e=>set('inn',e.target.value)}/></label>
    <label><span>КПП</span><input value={profile.kpp||''} onChange={e=>set('kpp',e.target.value)}/></label>
    <label><span>ОГРН</span><input value={profile.ogrn||''} onChange={e=>set('ogrn',e.target.value)}/></label>
    <label className="wide"><span>Юридический адрес</span><input value={profile.legal_address||''} onChange={e=>set('legal_address',e.target.value)}/></label>
    <label className="wide"><span>Фактический адрес</span><input value={profile.actual_address||''} onChange={e=>set('actual_address',e.target.value)}/></label>
    <label className="wide"><span>Банковские реквизиты</span><textarea rows={3} value={profile.bank_details||''} onChange={e=>set('bank_details',e.target.value)}/></label>
    {user.role==='contractor'&&<label className="wide contractor-services-profile"><span>Предоставляемые услуги</span><textarea rows={5} value={profile.provided_services||''} readOnly/></label>}
   </div>
  </section>
 </>
}
