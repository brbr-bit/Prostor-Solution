import { AlertTriangle, Bot, BriefcaseBusiness, CheckCircle2, Download, FileSignature, History, LoaderCircle, MessageSquare, MessageSquareText, Plus, Save, Search, Send, ShieldCheck, Sparkles, Star, WalletCards } from 'lucide-react'
import { useEffect, useState } from 'react'
import { api } from '../api'
import type { CatalogEntry, ChatMessage, Company, ContractorReview, CostEstimate, DemoUser, Revision, TemplateField, TemplateSchema, TemplateSummary, ValidationResult } from '../types'

function isVisible(field: TemplateField, payload: Record<string, any>) {
  const c = field.show_if
  if (!c) return true
  const v = payload[c.field]
  if ('equals' in c) return v === c.equals
  if (c.contains) return Array.isArray(v) && v.includes(c.contains)
  return true
}

function FieldEditor({ field, value, onChange, disabled }: { field: TemplateField; value: any; onChange: (v: any) => void; disabled: boolean }) {
  if (field.type === 'textarea') return <textarea value={value || ''} rows={4} placeholder={field.placeholder || ''} disabled={disabled} onChange={e => onChange(e.target.value)} />
  if (field.type === 'text' || field.type === 'date' || field.type === 'number') return <input type={field.type} value={value ?? ''} placeholder={field.placeholder || ''} disabled={disabled} onChange={e => onChange(field.type === 'number' ? (e.target.value === '' ? '' : Number(e.target.value)) : e.target.value)} />
  if (field.type === 'boolean') return <label className="switch-line"><input type="checkbox" checked={value === true} disabled={disabled} onChange={e => onChange(e.target.checked)} /><span>{value === true ? 'Да' : 'Нет'}</span></label>
  if (field.type === 'select') return <select value={value || ''} disabled={disabled} onChange={e => onChange(e.target.value)}><option value="">— выберите —</option>{(field.options || []).map(o => <option key={o}>{o}</option>)}</select>
  const arr = Array.isArray(value) ? value : []
  return <div className="choice-editor"><div className="choice-toolbar"><span>{field.type === 'stage_select' ? 'Отметьте этапы, которые должны войти в выполнение ТЗ.' : 'Можно выбрать несколько вариантов — каждый отмеченный пункт войдёт в состав работ.'}</span><b>Выбрано: {arr.length}</b></div><div className="choice-list">{(field.options || []).map(o => <label key={o} className={arr.includes(o) ? 'choice selected' : 'choice'}><input type="checkbox" checked={arr.includes(o)} disabled={disabled} onChange={() => onChange(arr.includes(o) ? arr.filter((x: string) => x !== o) : [...arr, o])} /><span>{o}</span></label>)}</div></div>
}

const riskName: Record<string, string> = { blocker: 'Блокирующий', high: 'Высокий', medium: 'Средний', low: 'Низкий' }
const actionName: Record<string, string> = {
  CREATE: 'Создано',
  UPDATE: 'Изменено',
  SUBMIT: 'Отправлено подрядчику',
  STATUS_ACCEPTED: 'Принято подрядчиком',
  STATUS_REVISION_REQUESTED: 'Запрошена доработка',
  STATUS_REJECTED: 'Отклонено',
  STATUS_COMPLETED: 'Завершено'
}
const rub = (x: number) => Number(x || 0).toLocaleString('ru-RU') + ' ₽'

type AiLine = { who: 'user' | 'assistant'; text: string; changes?: string[] }

export function ConstructorPage({
  user,
  openDraftId,
  initialTemplateId,
  initialFields,
  clearInitial
}: {
  user: DemoUser
  openDraftId?: string
  initialTemplateId?: string
  initialFields?: Record<string, unknown>
  clearInitial: () => void
}) {
  const [templates, setTemplates] = useState<TemplateSummary[]>([])
  const [templateId, setTemplateId] = useState(initialTemplateId || '')
  const [schema, setSchema] = useState<TemplateSchema | null>(null)
  const [payload, setPayload] = useState<Record<string, any>>(initialFields || {})
  const [validation, setValidation] = useState<ValidationResult>({ readiness: 0, risks: [], recommendations: [], field_status: {} })
  const [title, setTitle] = useState('Техническое задание')
  const [busy, setBusy] = useState(false)
  const [companies, setCompanies] = useState<Company[]>([])
  const [customers, setCustomers] = useState<any[]>([])
  const [customerId, setCustomerId] = useState(user.role === 'customer' ? user.user_id : '')
  const [contractorId, setContractorId] = useState('')
  const [contractorMatches, setContractorMatches] = useState<any[]>([])
  const [contractorBusy, setContractorBusy] = useState(false)
  const [contractorReviews, setContractorReviews] = useState<ContractorReview[]>([])
  const [contractorReviewBusy, setContractorReviewBusy] = useState(false)
  const [draftId, setDraftId] = useState<string | undefined>(openDraftId)
  const [status, setStatus] = useState('draft')
  const [chat, setChat] = useState<ChatMessage[]>([])
  const [history, setHistory] = useState<Revision[]>([])
  const [sideTab, setSideTab] = useState<'ai' | 'chat' | 'history'>('ai')
  const [msg, setMsg] = useState('')
  const [notice, setNotice] = useState('')
  const [estimate, setEstimate] = useState<CostEstimate | null>(null)
  const [aiText, setAiText] = useState('')
  const [aiBusy, setAiBusy] = useState(false)
  const [serviceSearch, setServiceSearch] = useState('')
  const [serviceResults, setServiceResults] = useState<CatalogEntry[]>([])
  const [serviceBusy, setServiceBusy] = useState(false)
  const [aiLog, setAiLog] = useState<AiLine[]>([
    {
      who: 'assistant',
      text: 'Готов изменить текущее ТЗ по вашему запросу.'
    }
  ])

  const readOnly = user.role === 'contractor' || (user.role === 'customer' && !['draft', 'revision_requested'].includes(status))

  useEffect(() => {
    api.templates().then(x => { setTemplates(x); if (!templateId && !openDraftId && x.length) setTemplateId(x[0].template_id) })
    api.companies().then(setCompanies)
    api.customers().then(setCustomers).catch(()=>{})
  }, [])

  function applyPartyProfile(profile:any, side:'customer'|'contractor') {
    if(!profile)return
    setPayload(p=>{
      const next={...p}
      if(side==='customer'){
        next.customer_full_name=profile.company_full_name||profile.company_name||next.customer_full_name||''
        next.customer_short_name=profile.company_short_name||profile.company_name||next.customer_short_name||''
        next.customer_signatory_name=profile.signatory_name||profile.full_name||profile.display_name||next.customer_signatory_name||''
        next.customer_signatory_position=profile.signatory_position||profile.position||next.customer_signatory_position||''
        next.customer_contact_name=profile.full_name||profile.display_name||next.customer_contact_name||''
        next.customer_phone=profile.phone||next.customer_phone||''
        next.customer_email=profile.email||next.customer_email||''
        next.customer_inn=profile.inn||next.customer_inn||''
        next.customer_kpp=profile.kpp||next.customer_kpp||''
        next.customer_legal_address=profile.legal_address||next.customer_legal_address||''
        next.customer_user_id=profile.user_id||customerId
      }else{
        next.contractor_short_name=profile.company_short_name||profile.company_name||next.contractor_short_name||''
        next.contractor_full_name=profile.company_full_name||profile.company_name||next.contractor_full_name||''
        next.contractor_signatory_name=profile.signatory_name||profile.full_name||profile.display_name||next.contractor_signatory_name||''
        next.contractor_signatory_position=profile.signatory_position||profile.position||next.contractor_signatory_position||''
        next.contractor_contact_name=profile.full_name||profile.display_name||next.contractor_contact_name||''
        next.contractor_phone=profile.phone||next.contractor_phone||''
        next.contractor_email=profile.email||next.contractor_email||''
        next.contractor_inn=profile.inn||next.contractor_inn||''
        next.contractor_kpp=profile.kpp||next.contractor_kpp||''
      }
      return next
    })
  }

  useEffect(()=>{if(!customerId)return;api.profile(customerId).then(x=>applyPartyProfile(x,'customer')).catch(()=>{})},[customerId])
  useEffect(()=>{if(!contractorId)return;api.companyProfile(contractorId).then(x=>applyPartyProfile(x,'contractor')).catch(()=>{})},[contractorId])

  async function autoPickContractor(){
    if(services.length===0){setNotice('Сначала добавьте услуги в состав работ.');return}
    setContractorBusy(true);setNotice('')
    try{
      const r=await api.rankContractors(user.user_id,services)
      const list=(r.companies||[]).slice(0,3)
      setContractorMatches(list)
      if(list.length){setContractorId(list[0].company_id);setNotice(`Подобран подрядчик: ${list[0].name}.`)}else setNotice('Для выбранных услуг подрядчик не найден.')
    }catch(e:any){setNotice(e.message)}finally{setContractorBusy(false)}
  }

  useEffect(() => {
    const q = serviceSearch.trim()
    if (!q) { setServiceResults([]); return }
    const timer = setTimeout(() => {
      setServiceBusy(true)
      api.serviceCatalog(q, 12).then(setServiceResults).catch(() => setServiceResults([])).finally(() => setServiceBusy(false))
    }, 250)
    return () => clearTimeout(timer)
  }, [serviceSearch])

  useEffect(() => {
    if (openDraftId) api.draft(openDraftId, user.user_id).then(d => {
      setDraftId(d.id)
      setTemplateId(d.template_id)
      setTitle(d.title)
      setPayload(d.payload || {})
      setCustomerId((d.payload as any)?.customer_user_id || d.owner_user_id || (user.role === 'customer' ? user.user_id : ''))
      setContractorId(d.contractor_company_id || '')
      setStatus(d.status)
      clearInitial()
    })
  }, [openDraftId, user.user_id])

  useEffect(() => {
    if (templateId) api.template(templateId).then(s => {
      setSchema(s)
      if (!draftId) {
        setTitle(s.name)
        setPayload(prev => Object.keys(prev).length ? prev : { selected_stages: s.default_stages.slice(), source_data: [], planned_amount: '' })
      }
    })
  }, [templateId])

  useEffect(() => {
    if (initialTemplateId && !draftId) {
      setTemplateId(initialTemplateId)
      setPayload({ ...initialFields })
      clearInitial()
    }
  }, [initialTemplateId])

  useEffect(() => {
    if (!schema) return
    const t = setTimeout(() => {
      api.validate(schema.id, payload).then(setValidation).catch(() => {})
      api.costEstimate(schema.id, payload).then(setEstimate).catch(() => {})
    }, 400)
    return () => clearTimeout(t)
  }, [schema, payload, draftId])

  async function refreshCollab(id = draftId) {
    if (!id) return
    const [m, h, d] = await Promise.all([
      api.messages(id, user.user_id),
      api.history(id, user.user_id),
      api.draft(id, user.user_id)
    ])
    setChat(m)
    setHistory(h)
    setStatus(d.status)
    setContractorId(d.contractor_company_id || '')
  }

  useEffect(() => {
    if (!draftId) return
    refreshCollab()
    const id = setInterval(() => refreshCollab().catch(() => {}), 7000)
    return () => clearInterval(id)
  }, [draftId, user.user_id])

  useEffect(() => {
    if (!contractorId) { setContractorReviews([]); return }
    setContractorReviewBusy(true)
    api.companyReviews(contractorId)
      .then(rows => setContractorReviews(rows))
      .catch(() => setContractorReviews([]))
      .finally(() => setContractorReviewBusy(false))
  }, [contractorId])

  function update(key: string, value: any) {
    setPayload(p => ({ ...p, [key]: value }))
  }

  const services = Array.isArray(payload.services) ? payload.services : []
  const selectedContractor = companies.find(x => x.company_id === contractorId)

  function addService(item: CatalogEntry) {
    setPayload(p => ({
      ...p,
      services: [
        ...(Array.isArray(p.services) ? p.services : []),
        {
          catalog_id: item.catalog_id,
          product_id: item.product_id,
          name: item.name,
          kind: item.kind,
          parent_name: item.product_name,
          unit: item.unit,
          unit_price: item.unit_price || 0,
          quantity: 1,
          parameters: {}
        }
      ]
    }))
    setServiceSearch('')
  }

  function updateService(index: number, patch: Record<string, any>) {
    setPayload(p => ({
      ...p,
      services: (Array.isArray(p.services) ? p.services : []).map((item: any, i: number) => i === index ? { ...item, ...patch } : item)
    }))
  }

  function removeService(index: number) {
    setPayload(p => ({ ...p, services: (Array.isArray(p.services) ? p.services : []).filter((_: any, i: number) => i !== index) }))
  }

  async function save() {
    if (!schema) return
    setBusy(true)
    setNotice('')
    try {
      let r
      if (draftId) {
        r = await api.updateDraft(draftId, {
          title,
          payload,
          user_id: user.user_id,
          contractor_company_id: contractorId || null,
          planned_amount: Number(payload.planned_amount || 0) || null
        })
      } else {
        r = await api.createDraft({
          title,
          template_id: schema.id,
          payload,
          user_id: user.user_id,
          contractor_company_id: contractorId || null,
          planned_amount: Number(payload.planned_amount || 0) || null
        })
        setDraftId(r.id)
      }
      setValidation(r)
      setNotice('ТЗ сохранено. Изменения добавлены в историю.')
      if (r.id) await refreshCollab(r.id)
      return r.id
    } catch (e: any) {
      setNotice('Ошибка: ' + e.message)
    } finally {
      setBusy(false)
    }
  }

  async function submit() {
    if (!schema || user.role === 'contractor') return
    if (!contractorId) { setNotice('Выберите подрядчика перед отправкой.'); return }
    if (!payload.planned_amount) { setNotice('Укажите плановую сумму или примените ориентировочную оценку.'); return }
    const id = draftId || await save()
    if (!id) return
    setBusy(true)
    try {
      const r = await api.submitDraft(id, {
        user_id: user.user_id,
        contractor_company_id: contractorId,
        planned_amount: Number(payload.planned_amount)
      })
      setValidation(r)
      setStatus('submitted')
      setNotice('ТЗ отправлено подрядчику. Пакет документов доступен для скачивания.')
      await refreshCollab(id)
    } catch (e: any) {
      setNotice('Не удалось отправить: ' + e.message)
    } finally {
      setBusy(false)
    }
  }

  async function downloadPackage() {
    let id = draftId
    if (!id && user.role !== 'contractor') { id = await save() }
    if (!id) { setNotice('Сначала сохраните ТЗ.'); return }
    setBusy(true)
    setNotice('Формирую пакет документов по исходному образцу…')
    try {
      const name = await api.package(id, user.user_id)
      setNotice(`Пакет «${name}» сформирован и передан в загрузки браузера.`)
    } catch (e: any) {
      setNotice('Не удалось скачать пакет: ' + e.message)
    } finally {
      setBusy(false)
    }
  }


  async function askAi() {
    if (!schema || !aiText.trim() || readOnly) return
    const text = aiText.trim()
    setAiText('')
    setAiBusy(true)
    setAiLog(x => [...x, { who: 'user', text }])
    try {
      const r = await api.constructorAssistant({
        user_id: user.user_id,
        template_id: schema.id,
        payload,
        message: text,
        draft_id: draftId
      })
      setPayload(r.payload)
      setValidation(r.validation)
      setEstimate(r.cost_estimate)
      setAiLog(x => [...x, { who: 'assistant', text: r.answer, changes: r.changes.map(c => c.label) }])
    } catch (e: any) {
      setAiLog(x => [...x, { who: 'assistant', text: 'Не удалось применить изменение: ' + e.message }])
    } finally {
      setAiBusy(false)
    }
  }

  async function sendMessage() {
    if (!draftId || !msg.trim()) return
    await api.sendMessage(draftId, user.user_id, msg.trim())
    setMsg('')
    await refreshCollab()
  }

  async function contractorStatus(s: string) {
    if (!draftId) return
    await api.setStatus(draftId, { user_id: user.user_id, status: s, comment: msg.trim() || undefined })
    setMsg('')
    await refreshCollab()
    setNotice('Состояние ТЗ обновлено.')
  }


  const sev = (s: string) => s === 'blocker' || s === 'high' ? 'risk-high' : s === 'medium' ? 'risk-medium' : 'risk-low'

  // Функция рендеринга содержимого боковой вкладки (исправляет сложный тернарный оператор)
  function renderSideTabContent() {
    if (sideTab === 'ai' && user.role !== 'contractor') {
      return (
        <>
          <div className="chat-thread ai-thread">
            {aiLog.map((m, i) => (
              <div key={i} className={m.who === 'user' ? 'chat-msg mine' : 'chat-msg ai'}>
                <b>{m.who === 'user' ? 'Вы' : 'ИИ-помощник'}</b>
                <p>{m.text}</p>
                {m.changes && m.changes.length > 0 && <small>Изменено: {m.changes.join(', ')}</small>}
              </div>
            ))}
          </div>
          <div className="ai-compose">
            <textarea
              rows={3}
              value={aiText}
              onChange={e => setAiText(e.target.value)}
              placeholder="Что изменить в текущем ТЗ?"
              onKeyDown={e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); askAi() } }}
            />
            <button className="primary-btn" onClick={askAi} disabled={aiBusy || readOnly}>
              {aiBusy ? <LoaderCircle className="spin" size={16} /> : <Bot size={16} />} Применить
            </button>
          </div>
        </>
      )
    }

    if (sideTab === 'chat') {
      if (!draftId) {
        return <div className="collab-empty">Сохраните ТЗ, чтобы открыть обсуждение с заказчиком или подрядчиком.</div>
      }
      return (
        <>
          <div className="chat-thread">
            {chat.length === 0 ? (
              <div className="collab-empty">Сообщений пока нет.</div>
            ) : (
              chat.map(m => (
                <div key={m.id} className={m.sender_user_id === user.user_id ? 'chat-msg mine' : 'chat-msg'}>
                  <b>{m.display_name}</b>
                  <p>{m.body}</p>
                  <small>{new Date(m.created_at).toLocaleString('ru-RU')}</small>
                </div>
              ))
            )}
          </div>
          <div className="chat-compose">
            <textarea rows={2} value={msg} onChange={e => setMsg(e.target.value)} placeholder="Сообщение другой стороне…" />
            <button className="primary-btn" onClick={sendMessage}><Send size={15} /></button>
          </div>
          {user.role === 'contractor' && (
            <div className="contractor-actions">
              <button onClick={() => contractorStatus('accepted')}><ShieldCheck size={15} /> Принять</button>
              <button onClick={() => contractorStatus('revision_requested')}>Запросить доработку</button>
              <button onClick={() => contractorStatus('rejected')}>Отклонить</button>
            </div>
          )}
        </>
      )
    }

    // history
    if (!draftId) {
      return <div className="collab-empty">История появится после первого сохранения.</div>
    }
    return (
      <div className="history-list">
        {history.map(h => (
          <div className="history-item" key={h.version}>
            <b>Версия {h.version} · {actionName[h.action] || 'Изменение'}</b>
            <span>{h.display_name || h.user_id}</span>
            <small>{h.readiness}% готовности · {new Date(h.created_at).toLocaleString('ru-RU')}</small>
            {h.changed_fields && h.changed_fields.length > 0 && <em>Изменено: {h.changed_fields.join(', ')}</em>}
          </div>
        ))}
      </div>
    )
  }

  return (
    <>
      <header className="page-header compact">
        <div>
          <span className="eyebrow">Техническое задание</span>
          <h1>{draftId ? title : 'Техническое задание'}</h1>
          <p>{schema?.name || 'Редактирование документа'}</p>
        </div>
        <div className="header-actions">
          {user.role !== 'contractor' && (
            <>
              <button className="secondary-btn" onClick={save} disabled={busy}><Save size={17} /> Сохранить</button>
              <button className="primary-btn" onClick={submit} disabled={busy || !['draft', 'revision_requested'].includes(status)}><Send size={17} /> Отправить подрядчику</button>
            </>
          )}
          {(draftId || user.role !== 'contractor') && (
            <button className="secondary-btn" onClick={downloadPackage} disabled={busy || !schema}><Download size={17} /> {busy ? 'Формирование…' : 'Пакет документов'}</button>
          )}
        </div>
      </header>
      {notice && <div className="notice-box">{notice}</div>}

      <div className="constructor-layout v3">
        <section className="form-panel">
          <div className="form-top" id="constructor-general">
            <label>
              <span>Тип ТЗ</span>
              <select value={templateId} disabled={readOnly || !!draftId} onChange={e => { setTemplateId(e.target.value); setPayload({}); setDraftId(undefined); setStatus('draft') }}>
                {templates.map(t => <option key={t.template_id} value={t.template_id}>{t.name}</option>)}
              </select>
            </label>
            <label>
              <span>Заказчик</span>
              <select value={customerId} disabled={readOnly} onChange={e=>setCustomerId(e.target.value)}>
                <option value="">— выбрать заказчика —</option>
                {customers.map(c=><option value={c.user_id} key={c.user_id}>{c.display_name}</option>)}
              </select>
            </label>
            <label>
              <span>Название документа</span>
              <input value={title} disabled={readOnly} onChange={e => setTitle(e.target.value)} />
            </label>
          </div>
          <div className="services-builder services-catalog services-pricing-panel" id="constructor-cost">
            <div className="services-title"><div><b>Состав работ</b></div></div>
            {!readOnly && <div className="service-search-box compact-search">
              <Search size={17} />
              <input value={serviceSearch} onChange={e => setServiceSearch(e.target.value)} placeholder="Поиск услуги, операции или расценки" />
              {serviceBusy && <LoaderCircle className="spin" size={16} />}
            </div>}
            {!readOnly && serviceSearch.trim() && <div className="service-search-results inline-results">
              {serviceResults.length === 0 && !serviceBusy ? <div className="service-empty">Ничего не найдено</div> : serviceResults.map(item => {
                const selected = services.some((x: any) => x.catalog_id === item.catalog_id)
                return <button type="button" className={selected ? 'service-result selected' : 'service-result'} key={item.catalog_id} disabled={selected} onClick={() => addService(item)}>
                  <span className="service-kind">{item.kind === 'operation' ? 'Операция' : item.kind === 'rate' ? 'Расценка' : 'Услуга'}</span>
                  <div><b>{item.name}</b><small>{item.product_name}{item.unit ? ` · ${item.unit}` : ''}</small></div>
                  <span className="service-score">{item.unit_price ? Number(item.unit_price).toLocaleString('ru-RU') + ' ₽' : '—'}</span>
                  <Plus size={16} />
                </button>
              })}
            </div>}
            <div className="services-table-wrap">
              <table className="services-table">
                <thead>
                  <tr>
                    <th>Наименование</th>
                    <th>Тип</th>
                    <th>Ед. изм.</th>
                    <th>Кол-во</th>
                    <th>Расценка</th>
                    <th>Сумма</th>
                    {!readOnly && <th></th>}
                  </tr>
                </thead>
                <tbody>
                  {services.length === 0 ? <tr><td colSpan={readOnly ? 6 : 7} className="table-empty">Позиции не добавлены</td></tr> : services.map((item: any, i: number) => {
                    const qty = Number(item.quantity || 1)
                    const unitPrice = Number(item.unit_price || 0)
                    const amount = qty * unitPrice
                    return <tr key={item.catalog_id || i}>
                      <td>
                        <b>{item.name}</b>
                        {item.parent_name && item.parent_name !== item.name && <small>{item.parent_name}</small>}
                      </td>
                      <td>{item.kind === 'operation' ? 'Операция' : item.kind === 'rate' ? 'Расценка' : 'Услуга'}</td>
                      <td>{item.unit || 'ед.'}</td>
                      <td>{readOnly ? qty : <input className="table-input" type="number" min={1} value={qty} onChange={e => updateService(i, { quantity: Math.max(1, Number(e.target.value || 1)) })} />}</td>
                      <td>{readOnly ? rub(unitPrice) : <input className="table-input" type="number" min={0} value={unitPrice} onChange={e => updateService(i, { unit_price: Math.max(0, Number(e.target.value || 0)) })} />}</td>
                      <td>{rub(amount)}</td>
                      {!readOnly && <td><button className="table-remove" onClick={() => removeService(i)}>×</button></td>}
                    </tr>
                  })}
                </tbody>
              </table>
            </div>
          </div>
          <div className="commercial-card compact-card">
            <div className="contractor-select-row"><label>
              <span>Подрядчик *</span>
              <select value={contractorId} disabled={readOnly} onChange={e => setContractorId(e.target.value)}>
                <option value="">— выбрать подрядчика —</option>
                {companies.map(c => <option value={c.company_id} key={c.company_id}>{c.name}{c.review_count ? ` · отзывы ${Number(c.review_average || 0).toFixed(1)}/5 (${c.review_count})` : ' · без отзывов'} · контрактов: ${c.contract_count||0} · проектов: ${c.historical_work_count||0}</option>)}
              </select>
            </label>{!readOnly&&<button className="secondary-btn contractor-auto-btn" onClick={autoPickContractor} disabled={contractorBusy||services.length===0}>{contractorBusy?'Подбор…':'Подобрать лучшего'}</button>}</div>
            {contractorMatches.length>0&&<div className="contractor-match-strip detailed">{contractorMatches.map((c:any,i:number)=><button type="button" key={c.company_id} className={contractorId===c.company_id?'selected':''} onClick={()=>setContractorId(c.company_id)}><span>{i+1}</span><b>{c.name}</b><strong>{Math.round(Number(c.score||0)*100)} / 100</strong><div className="contractor-match-rating"><Star size={13} fill="currentColor"/><b>{c.review_count?Number(c.review_average||0).toFixed(1):Number(c.rating||0).toFixed(1)}</b><small>/ 5</small></div><small className="contractor-match-facts"><span>{c.coverage_percent??0}% услуг</span><span><MessageSquareText size={12}/>{c.review_count||0} отзывов</span><span><FileSignature size={12}/>{c.contract_count||0} договоров</span><span><BriefcaseBusiness size={12}/>{c.historical_work_count||0} работ</span></small></button>)}</div>}
            {selectedContractor && <div className="contractor-rating-card contractor-rating-v19">
              <div className="contractor-rating-head">
                <b>{selectedContractor.name}</b>
                <span className="contractor-rating-number"><Star size={16} fill="currentColor"/><strong>{selectedContractor.review_count ? Number(selectedContractor.review_average || 0).toFixed(1) : Number(selectedContractor.rating || 0).toFixed(1)}</strong><small>/ 5</small><em>{selectedContractor.review_count||0} отзывов</em></span>
              </div>
              <div className="contractor-score-grid">
                <div><span>Качество</span><b>{selectedContractor.quality_average ? `${Number(selectedContractor.quality_average).toFixed(1)}/5` : '—'}</b></div>
                <div><span>Сроки</span><b>{selectedContractor.timeliness_average ? `${Number(selectedContractor.timeliness_average).toFixed(1)}/5` : '—'}</b></div>
                <div><span>Взаимодействие</span><b>{selectedContractor.communication_average ? `${Number(selectedContractor.communication_average).toFixed(1)}/5` : '—'}</b></div>
                <div><span>Стоимость</span><b>{selectedContractor.price_average ? `${Number(selectedContractor.price_average).toFixed(1)}/5` : '—'}</b></div>
                <div><span><FileSignature size={13}/> Договоры</span><b>{selectedContractor.contract_count||0}</b></div>
                <div><span><BriefcaseBusiness size={13}/> Подтверждённые работы</span><b>{selectedContractor.historical_work_count||0}</b></div>
              </div>
              <div className="contractor-review-list">
                {contractorReviewBusy ? <div className="contractor-review-empty">Загрузка отзывов…</div> : contractorReviews.length === 0 ? <div className="contractor-review-empty">Пока нет отзывов по завершённым ТЗ.</div> : contractorReviews.slice(0, 3).map(r => <div key={r.id} className="contractor-review-item"><b>{r.rating}/5 · {r.author_name}</b><small>Качество {r.quality_rating||r.rating}/5 · сроки {r.timeliness_rating||r.rating}/5 · взаимодействие {r.communication_rating||r.rating}/5 · стоимость {r.price_rating||r.rating}/5</small><span>{r.comment || 'Без комментария'}</span></div>)}
              </div>
            </div>}
          </div>
          {!schema ? (
            <div className="loading"><LoaderCircle className="spin" /> Загружаю шаблон…</div>
          ) : (
            schema.sections.map(section => (
              <div className="form-section clean" key={section.key}>
                <div className="section-body">
                  <h2>{section.title}<span>{section.weight}% готовности</span></h2>
                  {section.fields.filter(f => isVisible(f, payload)).map(field => (
                    <div className="field" key={field.key}>
                      <span>{field.label}{field.required && <i>*</i>}</span>
                      <FieldEditor field={field} value={payload[field.key]} disabled={readOnly} onChange={v => update(field.key, v)} />
                      
                    </div>
                  ))}
                </div>
              </div>
            ))
          )}
        </section>

        <aside className="quality-panel">
          <div className="quality-sticky">
            <h3>Проверка готовности</h3>
            <div className="sticky-actions">
              {user.role !== 'contractor' && (
                <>
                  <button className="secondary-btn" onClick={save} disabled={busy}><Save size={15} /> Сохранить</button>
                  <button className="primary-btn" onClick={submit} disabled={busy || !['draft', 'revision_requested'].includes(status)}><Send size={15} /> Отправить ТЗ</button>
                </>
              )}
            </div>
            <div className="gauge" style={{ '--value': `${validation.readiness * 3.6}deg` } as any}>
              <div><strong>{validation.readiness}%</strong><span>готовность</span></div>
            </div>
            <div className="quality-label">{validation.readiness >= 90 ? 'Готово к отправке' : validation.readiness >= 70 ? 'Требуются уточнения' : 'ТЗ требует доработки'}</div>

            {estimate && <div className="mini-cost-table price-breakdown"><h4>Позиции</h4>{estimate.line_items.map((line, i) => <div key={`l${i}`}><span>{line.name}<small>{line.quantity} × {rub(line.unit_price)}</small></span><b>{rub(line.amount)}</b></div>)}{estimate.factors.map((f,i)=><div key={`f${i}`} className="price-factor"><span>{f.name}<small>+{Math.round(Number(f.coefficient||0)*100)}%</small></span><b>+{rub(f.amount)}</b></div>)}<div className="price-total"><span>Итого</span><b>{rub(estimate.expected_amount)}</b></div></div>}

            <div className="risk-list">
              {validation.risks.length === 0 ? (
                <div className="no-risk"><CheckCircle2 size={18} /> Критических рисков нет</div>
              ) : (
                validation.risks.slice(0, 6).map((r, i) => (
                  <div className={`risk-item ${sev(r.severity)}`} key={i}>
                    <AlertTriangle size={17} />
                    <div><b>{riskName[r.severity] || 'Риск'}</b><span>{r.message}</span></div>
                  </div>
                ))
              )}
            </div>

            {estimate && (
              <div className="cost-card cost-card-compact">
                <div className="cost-head"><WalletCards size={18} /><span>Стоимость</span></div>
                <strong>{rub(estimate.expected_amount)}</strong>
                <small>{rub(estimate.min_amount)} – {rub(estimate.max_amount)}</small>
                {!readOnly && <button className="secondary-btn full" onClick={() => update('planned_amount', estimate.expected_amount)}>Применить сумму</button>}
              </div>
            )}

            <div className="collab-box" id="constructor-chat">
              <div className="collab-tabs three">
                {user.role !== 'contractor' && (
                  <button className={sideTab === 'ai' ? 'active' : ''} onClick={() => setSideTab('ai')}><Sparkles size={15} /> ИИ-помощник</button>
                )}
                <button className={sideTab === 'chat' ? 'active' : ''} onClick={() => setSideTab('chat')}><MessageSquare size={15} /> Обсуждение</button>
                <button className={sideTab === 'history' ? 'active' : ''} onClick={() => setSideTab('history')}><History size={15} /> История</button>
              </div>
              {renderSideTabContent()}
            </div>
          </div>
        </aside>
      </div>
    </>
  )
}