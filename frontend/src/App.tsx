import { useEffect, useState } from 'react'
import { api } from './api'
import { Layout } from './components/Layout'
import { AnalyticsPage } from './pages/AnalyticsPage'
import { ConstructorPage } from './pages/ConstructorPage'
import { DraftsPage } from './pages/DraftsPage'
import { HomePage } from './pages/HomePage'
import { AdminPage } from './pages/AdminPage'
import { ProfilePage } from './pages/ProfilePage'
import type { DemoUser, PageKey } from './types'
import './styles.css'

export default function App(){
 const [page,setPage]=useState<PageKey>('home');const[health,setHealth]=useState<any>(null);const[users,setUsers]=useState<DemoUser[]>([]);const[currentUser,setCurrentUserState]=useState<DemoUser|undefined>();
 const[initialTemplateId,setInitialTemplateId]=useState<string|undefined>();const[initialFields,setInitialFields]=useState<Record<string,unknown>|undefined>();const[openDraftId,setOpenDraftId]=useState<string|undefined>();
 useEffect(()=>{api.users().then(list=>{setUsers(list);const saved=localStorage.getItem('prostor_user');const u=list.find(x=>x.user_id===saved)||list.find(x=>x.role==='customer')||list[0];setCurrentUserState(u)}).catch(()=>{})},[])
 useEffect(()=>{let stopped=false;const poll=()=>api.health().then(x=>{if(!stopped)setHealth(x)}).catch(()=>{if(!stopped)setHealth({status:'unavailable'})});poll();const id=setInterval(poll,5000);return()=>{stopped=true;clearInterval(id)}},[])
 useEffect(()=>{if(currentUser)api.auditEvent({user_id:currentUser.user_id,action:'OPEN_PAGE',details:{page}}).catch(()=>{})},[page,currentUser?.user_id])
 function setCurrentUser(u:DemoUser){setCurrentUserState(u);localStorage.setItem('prostor_user',u.user_id);setPage(u.role==='contractor'?'drafts':u.role==='admin'?'analytics':'home');api.auditEvent({user_id:u.user_id,action:'SWITCH_PROFILE',details:{role:u.role}}).catch(()=>{})}
 function createTz(templateId?:string,fields?:Record<string,unknown>){setOpenDraftId(undefined);setInitialTemplateId(templateId);setInitialFields(fields);setPage('constructor')}
 function openDraft(id:string){setOpenDraftId(id);setPage('constructor')}
 if(!currentUser)return <div className="loading-page">Загрузка профилей…</div>
 return <Layout page={page} setPage={setPage} health={health} users={users} currentUser={currentUser} setCurrentUser={setCurrentUser}>
   {page==='home'&&<HomePage setPage={setPage} user={currentUser} onCreateTz={createTz} onOpenDraft={openDraft}/>} 
   {page==='constructor'&&<ConstructorPage user={currentUser} openDraftId={openDraftId} initialTemplateId={initialTemplateId} initialFields={initialFields} clearInitial={()=>{setInitialTemplateId(undefined);setInitialFields(undefined);setOpenDraftId(undefined)}}/>}
   {page==='drafts'&&<DraftsPage user={currentUser} onOpen={openDraft}/>} 
   {page==='profile'&&<ProfilePage user={currentUser} onSaved={()=>api.users().then(list=>{setUsers(list);const u=list.find(x=>x.user_id===currentUser.user_id);if(u)setCurrentUserState(u)})}/>} 
   {page==='analytics'&&<AnalyticsPage user={currentUser}/>} 
   {page==='admin'&&<AdminPage user={currentUser} users={users} refreshUsers={()=>api.users().then(setUsers)}/>} 
 </Layout>
}
