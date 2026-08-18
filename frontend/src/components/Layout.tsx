import type { ReactNode } from 'react'
import { BarChart3, FileCheck2, Files, Home, ShieldCheck, Sparkles, UserRound } from 'lucide-react'
import type { DemoUser, PageKey } from '../types'

const baseNav:Array<{key:PageKey;label:string;icon:any;roles?:string[]}>= [
  {key:'home',label:'Главная',icon:Home},
  {key:'constructor',label:'Конструктор ТЗ',icon:FileCheck2,roles:['customer','admin']},
  {key:'drafts',label:'ТЗ и заявки',icon:Files},
  {key:'profile',label:'Профиль',icon:UserRound},
  {key:'analytics',label:'Аналитика',icon:BarChart3,roles:['admin']},
  {key:'admin',label:'Администрирование',icon:ShieldCheck,roles:['admin']}
]

export function Layout({page,setPage,children,health,users,currentUser,setCurrentUser}:{page:PageKey;setPage:(p:PageKey)=>void;children:ReactNode;health:any;users:DemoUser[];currentUser?:DemoUser;setCurrentUser:(u:DemoUser)=>void}){
  const nav=baseNav.filter(x=>!x.roles||x.roles.includes(currentUser?.role||'customer'))
  return (
    <div className="app-shell top-shell">
      <header className="topbar">
        <div className="topbar-brand">
          <div className="brand-mark"><Sparkles size={18}/></div>
          <div>
            <strong>ПРОСТОР</strong>
            <span>Управление проектами</span>
          </div>
        </div>
        <nav className="topnav">
          {nav.map(item=>{
            const Icon=item.icon
            return <button key={item.key} className={page===item.key?'topnav-item active':'topnav-item'} onClick={()=>setPage(item.key)}><Icon size={16}/><span>{item.label}</span></button>
          })}
        </nav>
        <div className="topbar-side">
          <div className="topbar-health">
            <span className={`status-dot ${health?.ai_model?'ok':'warn'}`}></span>
            <b>{!health?'Проверка':health.status==='unavailable'?'Сервер недоступен':health.ai_model?'ИИ подключён':'Резервный режим'}</b>
          </div>
          <div className="topbar-profile">
            <UserRound size={15}/>
            <select value={currentUser?.user_id||''} onChange={e=>{const u=users.find(x=>x.user_id===e.target.value);if(u)setCurrentUser(u)}}>
              {users.map(u=><option key={u.user_id} value={u.user_id}>{u.display_name} · {u.role==='customer'?'Заказчик':u.role==='contractor'?'Подрядчик':'Администратор'}</option>)}
            </select>
          </div>
        </div>
      </header>
      <main className="main-content top-main">{children}</main>
    </div>
  )
}
