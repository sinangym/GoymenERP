import { AI_FEEDBACK_TEXT as FEEDBACK } from './aiFeedbackText'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { shellRoutes } from '../shell/router'
import { SHELL_CAPABILITY_CONTRACT_VERSION } from '../shell/api'
import { AI_PANEL_CAPABILITY } from './aiCapabilities'
import { AI_TEXT } from './aiText'
import { DRAFT_TEXT } from './documentDraftText'
import { AI_DEFINED_QUERY_TEXT as QUERY } from './aiDefinedQueryText'
import { WORK_COMMAND_TEXT } from './workCommandText'

const A_ID = 'aaaaaaaa-0000-0000-0000-000000000001'
const B_ID = 'bbbbbbbb-0000-0000-0000-000000000002'
const USER_A = '11111111-1111-1111-1111-111111111111'

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

const TOOL_ID = 'test.item-summary.v1'
const TARGET_ID = 'cccccccc-0000-0000-0000-000000000003'
const DISABLED = { availability: 'disabled', panelAvailable: false, tools: [] }
const READY_TOOL = { toolId: TOOL_ID, version: '1', ownerModule: 'test', dataClass: 'Internal' }
const READY = { availability: 'ready', panelAvailable: true, tools: [READY_TOOL] }

type AskHandler = (body: unknown, companyId: string | null) => Response | Promise<Response>

function installFetch(
  capabilities: readonly string[] = [],
  ai: { readonly capabilities?: () => Response; readonly ask?: AskHandler; readonly feedback?: (url: string, init?: RequestInit) => Response; readonly identity?: () => { userId: string; authenticationSessionBinding: string } } = {},
) {
  const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input.toString()
    const companyId = (init?.headers as Record<string, string> | undefined)?.['X-Company-Id'] ?? null
    if (url.includes('/identity/me')) {
      return json({
        userId: USER_A,
        displayName: 'Kullanıcı A',
        email: 'test@example.com',
        allowedCompanyIds: [A_ID, B_ID],
        mustChangePassword: false, localCredentialVersion: null, authenticationSessionBinding: `v1.${'a1'.repeat(32)}`,
        ...ai.identity?.(),
      })
    }
    if (url.includes('/organization/companies')) {
      return json([
        { id: A_ID, code: 'GDC', legalName: 'Göymen A', isPlaceholder: true },
        { id: B_ID, code: 'GSP', legalName: 'Göymen B', isPlaceholder: true },
      ])
    }
    if (url.includes('/shell/capabilities')) {
      return json({
        contractVersion: SHELL_CAPABILITY_CONTRACT_VERSION,
        generation: companyId === B_ID ? 'gen-b-1' : 'gen-a-1',
        capabilities,
      })
    }
    // Plan AI-3: the server is the authority on whether AI may be used; by default it says AI is off.
    if (url.endsWith('/ai/capabilities')) return ai.capabilities ? ai.capabilities() : json(DISABLED)
    if (url.includes('/ai/answers/') && ai.feedback) return ai.feedback(url,init)
    if (url.endsWith('/ai/ask') && init?.method === 'POST' && ai.ask) {
      return ai.ask(JSON.parse(String(init.body)), companyId)
    }
    throw new Error(`unexpected fetch: ${url}`)
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

function askCalls(fetchMock: ReturnType<typeof installFetch>) {
  return fetchMock.mock.calls.filter(([input]) => String(input).includes('/ai/ask'))
}

async function openPanel() {
  await userEvent.click(await screen.findByRole('button', { name: AI_TEXT.toggle }))
  return screen.getByRole('complementary', { name: AI_TEXT.panelLabel })
}

function renderShell(path = '/') {
  const router = createMemoryRouter(shellRoutes, { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(
    <ShellProvider queryClient={queryClient}>
      <RouterProvider router={router} />
    </ShellProvider>,
  )
  return { router, queryClient }
}

beforeEach(() => {
  try {
    window.localStorage.clear()
  } catch {
    // ignore
  }
  vi.stubGlobal('navigator', { onLine: true })
})
afterEach(() => {
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('Plan AI-5 — sağ AI paneli', () => {
  it('ortak panelde Work hazırlığını açar fakat doğrulanmış kayıt olmadan not hedefi veya komut üretmez', async () => {
    const fetchMock = installFetch([AI_PANEL_CAPABILITY], { capabilities: () => json(READY) })
    renderShell()
    const panel = await openPanel()
    await userEvent.click(await within(panel).findByRole('button', { name: WORK_COMMAND_TEXT.tab }))
    expect(await within(panel).findByRole('heading', { name: WORK_COMMAND_TEXT.heading })).toBeTruthy()
    expect(within(panel).getByText(WORK_COMMAND_TEXT.noRecord)).toBeTruthy()
    expect(within(panel).getByRole('button', { name: WORK_COMMAND_TEXT.prepare }).hasAttribute('disabled')).toBe(true)
    expect(fetchMock.mock.calls.filter(([input]) => String(input).includes('/ai/work-commands'))).toHaveLength(0)
    expect(askCalls(fetchMock)).toHaveLength(0)
  })

  it('her sayfada açma düğmesi var; panel kapalı başlar ve açılınca AI kapalı durumunu dürüstçe gösterir', async () => {
    const fetchMock = installFetch()
    renderShell()
    const toggle = await screen.findByRole('button', { name: AI_TEXT.toggle })
    expect(toggle.getAttribute('aria-expanded')).toBe('false')
    expect(screen.queryByRole('complementary', { name: AI_TEXT.panelLabel })).toBeNull()

    await userEvent.click(toggle)
    const panel = screen.getByRole('complementary', { name: AI_TEXT.panelLabel })
    expect(toggle.getAttribute('aria-expanded')).toBe('true')
    expect(toggle.getAttribute('aria-controls')).toBe(panel.id)
    expect(await within(panel).findByText(AI_TEXT.unavailableTitle)).toBeTruthy()
    expect(within(panel).getByText(AI_TEXT.unavailableBody)).toBeTruthy()
    // No input, no send button, no mock answer: AI is off and the panel says so.
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(within(panel).getAllByRole('button')).toHaveLength(1)
    // ERP stays usable: the page content is still there next to the panel.
    expect(screen.getByText('Ortak kabuk hazır')).toBeTruthy()
    // The panel asked the server (with the committed company as request context) and never sent a question.
    const capabilityRead = fetchMock.mock.calls.find(([input]) => String(input).endsWith('/ai/capabilities'))
    expect((capabilityRead?.[1]?.headers as Record<string, string>)['X-Company-Id']).toBe(A_ID)
    expect(askCalls(fetchMock)).toHaveLength(0)
  })

  it('yetenek bildirilse de runtime yokken sahte cevap veya giriş alanı çizilmez', async () => {
    const fetchMock = installFetch([AI_PANEL_CAPABILITY])
    renderShell()
    const panel = await openPanel()
    expect(await within(panel).findByText(AI_TEXT.unavailableTitle)).toBeTruthy()
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(askCalls(fetchMock)).toHaveLength(0)
  })

  it.each([
    ['yapılandırma hazır değil', { availability: 'unavailable', panelAvailable: false, tools: [] }, AI_TEXT.runtimeUnavailableTitle],
    ['panel yetkisi yok', { availability: 'ready', panelAvailable: false, tools: [] }, AI_TEXT.panelForbiddenTitle],
  ])('%s: yalnız dürüst durum çizilir, giriş alanı ve gönder düğmesi yoktur', async (_name, body, title) => {
    const fetchMock = installFetch([], { capabilities: () => json(body) })
    renderShell()
    const panel = await openPanel()
    expect(await within(panel).findByText(title)).toBeTruthy()
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(within(panel).getAllByRole('button')).toHaveLength(1)
    expect(askCalls(fetchMock)).toHaveLength(0)
  })

  it('okunabilir araç yok: soru bölümünde yalnız dürüst durum çizilir; belgeden taslak bölümü ayrıca seçilebilir', async () => {
    const fetchMock = installFetch([], { capabilities: () => json({ availability: 'ready', panelAvailable: true, tools: [] }) })
    renderShell()
    const panel = await openPanel()
    expect(await within(panel).findByText(AI_TEXT.noToolsTitle)).toBeTruthy()
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(within(panel).queryByRole('button', { name: AI_TEXT.submit })).toBeNull()
    expect(within(panel).getByRole('button', { name: DRAFT_TEXT.tabDraft })).toBeTruthy()
    expect(askCalls(fetchMock)).toHaveLength(0)
  })

  it('bozuk yetenek cevabı (kapalı panelde araç) kabul edilmez; form çizilmez', async () => {
    installFetch([], { capabilities: () => json({ availability: 'disabled', panelAvailable: false, tools: [READY_TOOL] }) })
    renderShell()
    const panel = await openPanel()
    await waitFor(() => expect(panel.querySelector('[data-state="malformed-response"]')).not.toBeNull())
    expect(within(panel).queryByText(AI_TEXT.unavailableTitle)).toBeNull()
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(within(panel).queryByRole('button', { name: AI_TEXT.submit })).toBeNull()
  })

  it('araç hazırsa soru sunucuya şirket gövdede olmadan gider; cevap kaynak kaydıyla çizilir', async () => {
    const asked: { body: unknown; companyId: string | null }[] = []
    installFetch([], {
      capabilities: () => json(READY),
      ask: (body, companyId) => {
        asked.push({ body, companyId })
        return json({
          outcome: 'answered',
          toolResults: [
            {
              toolId: TOOL_ID,
              toolVersion: '1',
              outcome: 'succeeded',
              contentJson: '{"name":"Sentetik kalem"}',
              source: {
                targetKind: 'test-item',
                targetId: TARGET_ID,
                title: 'Sentetik kaynak',
                sourceVersion: '7',
                asOfUtc: '2026-11-15T08:00:00+00:00',
                dataClass: 'Internal',
              },
            },
          ],
          answer: {
            text: '[1] Sentetik kaynak (7, 2026-11-15): name: Sentetik kalem;',
            citations: [
              {
                toolId: TOOL_ID,
                toolVersion: '1',
                targetKind: 'test-item',
                targetId: TARGET_ID,
                title: 'Sentetik kaynak',
                sourceVersion: '7',
                asOfUtc: '2026-11-15T08:00:00+00:00',
              },
            ],
            modelDeployment: 'sentetik-yerel-model',
            policyVersion: 'ai.gateway-policy:1',
          },
        })
      },
    })
    renderShell()
    const panel = await openPanel()
    const question = await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel })
    const reminder = within(panel).getByText(AI_TEXT.questionSensitiveReminder)
    expect(question.getAttribute('aria-describedby')?.split(' ')).toContain(reminder.id)
    await userEvent.type(question, 'Kalem özeti nedir?')
    await userEvent.type(within(panel).getByRole('textbox', { name: AI_TEXT.argumentsLabel }), '{{"itemId":"SENTETIK-1"}')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))

    expect(await within(panel).findByText('Sentetik kaynak')).toBeTruthy()
    expect(within(panel).getByText('[1] Sentetik kaynak (7, 2026-11-15): name: Sentetik kalem;')).toBeTruthy()
    expect(within(panel).getByText(AI_TEXT.citationsHeading)).toBeTruthy()
    expect(within(panel).getByText('{"name":"Sentetik kalem"}')).toBeTruthy()
    expect(within(panel).getByText('Şirket içi')).toBeTruthy()
    expect(asked).toEqual([
      {
        body: { question: 'Kalem özeti nedir?', toolId: TOOL_ID, toolVersion: '1', arguments: { itemId: 'SENTETIK-1' } },
        companyId: A_ID,
      },
    ])
  })

  it('istemci doğrulaması: boş soru ve nesne olmayan argüman gönderilmez', async () => {
    const fetchMock = installFetch([], { capabilities: () => json(READY), ask: () => json({}, 500) })
    renderShell()
    const panel = await openPanel()
    await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel })
    await userEvent.type(within(panel).getByRole('textbox', { name: AI_TEXT.argumentsLabel }), '[[1]')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    expect(within(panel).getByText(AI_TEXT.questionInvalid)).toBeTruthy()
    expect(within(panel).getByText(AI_TEXT.argumentsInvalid)).toBeTruthy()
    expect(askCalls(fetchMock)).toHaveLength(0)
  })

  it('sunucu ai_request_invalid derse yalnız bilinen alanlar işaretlenir', async () => {
    installFetch([], {
      capabilities: () => json(READY),
      ask: () => json({ status: 400, code: 'ai_request_invalid', invalidFields: ['arguments', 'unknown'] }, 400),
    })
    renderShell()
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Soru')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    expect(await within(panel).findByText(AI_TEXT.argumentsInvalid)).toBeTruthy()
    expect(within(panel).queryByText(AI_TEXT.questionInvalid)).toBeNull()
  })

  it.each([
    [503, 'ai_tool_unavailable', AI_TEXT.askToolUnavailableTitle],
    [503, 'ai_disabled', AI_TEXT.askDisabledTitle],
    [503, 'ai_feature_disabled', AI_TEXT.askFeatureDisabledTitle],
    [503, 'ai_budget_exhausted', AI_TEXT.askBudgetExhaustedTitle],
  ])('soru %i %s ile reddedilirse dürüst durum gösterilir, sahte cevap yoktur', async (status, code, title) => {
    installFetch([], { capabilities: () => json(READY), ask: () => json({ status, code }, status) })
    renderShell()
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Soru')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    expect(await within(panel).findByText(title)).toBeTruthy()
    expect(within(panel).queryByText(AI_TEXT.answerHeading)).toBeNull()
  })

  it('kaynak cevabı desteklemiyorsa (cannot_answer) model metni yerine "cevap veremem" gösterilir', async () => {
    installFetch([], {
      capabilities: () => json(READY),
      ask: () =>
        json({
          outcome: 'cannot_answer',
          toolResults: [{ toolId: TOOL_ID, toolVersion: '1', outcome: 'not_found', contentJson: null, source: null }],
          answer: null,
        }),
    })
    renderShell()
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Soru')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    expect(await within(panel).findByText(AI_TEXT.cannotAnswer)).toBeTruthy()
    expect(within(panel).getByText(AI_TEXT.resultNotFound)).toBeTruthy()
    expect(within(panel).queryByText(AI_TEXT.citationsHeading)).toBeNull()
  })

  it('soru 403 sonrası yeni yetki okuması paneli kapalı tutar; eski soru ve yeniden gönderme kalmaz', async () => {
    let refused = false
    const capabilityRead = vi.fn(() => json(refused ? { availability: 'ready', panelAvailable: false, tools: [] } : READY))
    const fetchMock = installFetch([], { capabilities: capabilityRead, ask: () => {
      refused = true
      return json({ status: 403, code: 'ai_tool_not_allowed' }, 403)
    } })
    renderShell()
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Soru')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    // The real shared boundary strips the old generation; its AskForm cannot retain the old response or authority.
    expect(await within(panel).findByText(AI_TEXT.panelForbiddenTitle)).toBeTruthy()
    expect(capabilityRead).toHaveBeenCalledTimes(2)
    expect(askCalls(fetchMock)).toHaveLength(1)
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(within(panel).queryByRole('button', { name: AI_TEXT.submit })).toBeNull()
    expect(within(panel).queryByText(AI_TEXT.answerHeading)).toBeNull()
  })

  it('Escape ve kapat düğmesi paneli kapatır; odak açma düğmesine döner', async () => {
    installFetch()
    renderShell()
    const toggle = await screen.findByRole('button', { name: AI_TEXT.toggle })
    await userEvent.click(toggle)
    expect(document.activeElement?.id).toBe('ai-panel-heading')
    await userEvent.keyboard('{Escape}')
    expect(screen.queryByRole('complementary', { name: AI_TEXT.panelLabel })).toBeNull()
    expect(document.activeElement).toBe(toggle)

    await userEvent.click(toggle)
    await userEvent.click(screen.getByRole('button', { name: AI_TEXT.close }))
    expect(screen.queryByRole('complementary', { name: AI_TEXT.panelLabel })).toBeNull()
    expect(document.activeElement).toBe(toggle)
  })

  it('Escape panel dışındayken (sayfada) paneli kapatmaz; panel kapanınca odak dışarıdaysa yerinde kalır', async () => {
    installFetch()
    renderShell()
    const toggle = await screen.findByRole('button', { name: AI_TEXT.toggle })
    await userEvent.click(toggle)
    const main = screen.getByRole('main')
    main.focus()
    await userEvent.keyboard('{Escape}')
    expect(screen.getByRole('complementary', { name: AI_TEXT.panelLabel })).toBeTruthy()
    // Closing from the toggle while focus is on the toggle: focus stays on the toggle.
    await userEvent.click(toggle)
    expect(screen.queryByRole('complementary', { name: AI_TEXT.panelLabel })).toBeNull()
    expect(document.activeElement).toBe(toggle)
  })

  it('şirket değişince panel kapanır; panel durumu başka şirket bağlamına taşınmaz', async () => {
    installFetch()
    renderShell()
    await userEvent.click(await screen.findByRole('button', { name: AI_TEXT.toggle }))
    expect(screen.getByRole('complementary', { name: AI_TEXT.panelLabel })).toBeTruthy()

    const picker = screen.getByRole('combobox')
    await userEvent.selectOptions(picker, B_ID)
    await waitFor(() => expect((screen.getByRole('combobox') as HTMLSelectElement).value).toBe(B_ID))
    // Focus was on the company picker, not in the panel: closing the panel does not move it to the AI toggle.
    expect(document.activeElement).not.toBe(screen.getByRole('button', { name: AI_TEXT.toggle }))
    await waitFor(() => expect(screen.queryByRole('complementary', { name: AI_TEXT.panelLabel })).toBeNull())
    expect(screen.getByRole('button', { name: AI_TEXT.toggle }).getAttribute('aria-expanded')).toBe('false')
  })
})


const GENERAL_RESPONSE={outcome:'answered',mode:'general-chat',toolResults:[],answer:{text:'SENTETIK genel sohbet cevabı',grounded:false,citations:[],modelDeployment:'sentetik',policyVersion:'policy:1'}}
const ERP_SOURCE={targetKind:'test-item',targetId:TARGET_ID,title:'SENTETIK ERP kaynağı',sourceVersion:'1',asOfUtc:'2026-11-27T00:00:00Z',dataClass:'Internal'}
const ERP_RESPONSE={outcome:'answered',toolResults:[{toolId:TOOL_ID,toolVersion:'1',outcome:'succeeded',contentJson:'{}',source:ERP_SOURCE}],
 answer:{text:'SENTETIK eski ERP cevabı',citations:[{toolId:TOOL_ID,toolVersion:'1',targetKind:ERP_SOURCE.targetKind,targetId:TARGET_ID,title:ERP_SOURCE.title,sourceVersion:'1',asOfUtc:ERP_SOURCE.asOfUtc}],modelDeployment:'sentetik',policyVersion:'policy:1'}}

describe('WP-B5 existing panel mode boundary',()=>{
 it('defaults to ERP with no tools, yet allows an explicit general request and honestly shows unsupported Fake availability',async()=>{
  const fetch=installFetch([],{capabilities:()=>json({...READY,tools:[]}),ask:()=>json({status:503,code:'service_unavailable'},503)})
  renderShell();const panel=await openPanel()
  expect(await within(panel).findByText(AI_TEXT.noToolsTitle)).toBeTruthy()
  expect(within(panel).getByRole('button',{name:AI_TEXT.erpMode}).getAttribute('aria-pressed')).toBe('true')
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
  const question=within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel})
  expect(within(panel).queryByRole('combobox')).toBeNull()
  expect(within(panel).queryByRole('textbox',{name:AI_TEXT.argumentsLabel})).toBeNull()
  await userEvent.type(question,'SENTETIK genel soru')
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
  await waitFor(()=>expect(panel.querySelector('[data-state="service-unavailable"]')).not.toBeNull())
  const call=askCalls(fetch)[0]!
  expect(JSON.parse(String(call[1]!.body))).toEqual({question:'SENTETIK genel soru',mode:'general-chat'})
  expect((call[1]!.headers as Record<string,string>)['X-Company-Id']).toBe(A_ID)
  expect(within(panel).queryByText(AI_TEXT.answerHeading)).toBeNull()
 })
 it('shows only ungrounded general text, never ERP sources or citation headings',async()=>{
  installFetch([],{capabilities:()=>json(READY),ask:()=>json(GENERAL_RESPONSE)})
  renderShell();const panel=await openPanel()
  await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
  await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK soru')
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
  expect(await within(panel).findByText(GENERAL_RESPONSE.answer.text)).toBeTruthy()
  expect(within(panel).getByText(AI_TEXT.generalUngrounded)).toBeTruthy()
  expect(within(panel).queryByText(AI_TEXT.readSourcesHeading)).toBeNull()
  expect(within(panel).queryByText(AI_TEXT.citationsHeading)).toBeNull()
 })
 it('uses the general cannot-answer notice without a fabricated answer or ERP source claim',async()=>{
  installFetch([],{capabilities:()=>json(READY),ask:()=>json({...GENERAL_RESPONSE,outcome:'cannot_answer',answer:null})})
  renderShell();const panel=await openPanel()
  await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
  await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK soru')
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
  expect(await within(panel).findByText(AI_TEXT.generalCannotAnswer)).toBeTruthy()
  expect(within(panel).queryByText(AI_TEXT.cannotAnswer)).toBeNull()
  expect(within(panel).queryByText(AI_TEXT.readSourcesHeading)).toBeNull()
 })
 it.each([
  ['ERP response',ERP_RESPONSE],['ERP results',{...GENERAL_RESPONSE,toolResults:ERP_RESPONSE.toolResults}],
  ['ERP citations',{...GENERAL_RESPONSE,answer:{...GENERAL_RESPONSE.answer,citations:ERP_RESPONSE.answer.citations}}],
  ['grounded answer',{...GENERAL_RESPONSE,answer:{...GENERAL_RESPONSE.answer,grounded:true}}],
  ['missing mode',{...GENERAL_RESPONSE,mode:undefined}],['wrong mode',{...GENERAL_RESPONSE,mode:'erp'}],
 ])('refuses general %s rather than displaying cross-mode or malformed text',async(_label,response)=>{
  installFetch([],{capabilities:()=>json(READY),ask:()=>json(response)})
  renderShell();const panel=await openPanel()
  await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
  await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK soru')
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
  await waitFor(()=>expect(panel.querySelector('[data-state="malformed-response"]')).not.toBeNull())
  expect(within(panel).queryByText(GENERAL_RESPONSE.answer.text)).toBeNull()
  expect(within(panel).queryByText(ERP_RESPONSE.answer.text)).toBeNull()
 })
 it('clears question, previous answer, selected tool and arguments when switching modes',async()=>{
  const other={...READY_TOOL,toolId:'test.other-summary.v1'}
  const fetch=installFetch([],{capabilities:()=>json({...READY,tools:[READY_TOOL,other]}),ask:body=>json((body as {mode?:string}).mode==='general-chat'?GENERAL_RESPONSE:ERP_RESPONSE)})
  renderShell();const panel=await openPanel()
  const question=await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
  await userEvent.selectOptions(within(panel).getByRole('combobox'),`${other.toolId}@1`)
  await userEvent.type(question,'SENTETIK önceki ERP soru')
  fireEvent.change(within(panel).getByRole('textbox',{name:AI_TEXT.argumentsLabel}),{target:{value:JSON.stringify({id:'SENTETIK'})}})
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
  await within(panel).findByText(ERP_RESPONSE.answer.text)
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
  expect((within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}) as HTMLTextAreaElement).value).toBe('')
  expect(within(panel).queryByText(ERP_RESPONSE.answer.text)).toBeNull()
  await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK genel soru')
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
  await within(panel).findByText(GENERAL_RESPONSE.answer.text)
  expect(JSON.parse(String(askCalls(fetch)[1]![1]!.body))).toEqual({question:'SENTETIK genel soru',mode:'general-chat'})
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.erpMode}))
  expect((within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}) as HTMLTextAreaElement).value).toBe('')
  expect((within(panel).getByRole('textbox',{name:AI_TEXT.argumentsLabel}) as HTMLTextAreaElement).value).toBe('')
  expect((within(panel).getByRole('combobox') as HTMLSelectElement).value).toBe(`${TOOL_ID}@1`)
  expect(within(panel).queryByText(GENERAL_RESPONSE.answer.text)).toBeNull()
 })
 it.each([false,true])('aborts and ignores a late old-mode response, initially general=%s',async general=>{
  let release!:(response:Response)=>void
  const fetch=installFetch([],{capabilities:()=>json(READY),ask:()=>new Promise<Response>(resolve=>{release=resolve})})
  renderShell();const panel=await openPanel()
  await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
  if(general)await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
  await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK eski soru')
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
  const signal=askCalls(fetch)[0]![1]!.signal!
  await userEvent.click(within(panel).getByRole('button',{name:general?AI_TEXT.erpMode:AI_TEXT.generalMode}))
  expect(signal.aborted).toBe(true)
  await act(async()=>{release(json(general?GENERAL_RESPONSE:ERP_RESPONSE));await Promise.resolve()})
  expect(within(panel).queryByText(GENERAL_RESPONSE.answer.text)).toBeNull()
  expect(within(panel).queryByText(ERP_RESPONSE.answer.text)).toBeNull()
  expect((within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}) as HTMLTextAreaElement).value).toBe('')
  expect(askCalls(fetch)).toHaveLength(1)
 })
 it('does not carry a late general response or mode into a newly committed company',async()=>{
  let release!:(response:Response)=>void
  const fetch=installFetch([],{capabilities:()=>json(READY),ask:()=>new Promise<Response>(resolve=>{release=resolve})})
  renderShell();const panel=await openPanel()
  await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
  await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK eski şirket sorusu')
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
  await userEvent.selectOptions(screen.getByRole('combobox'),B_ID)
  await waitFor(()=>expect(screen.queryByRole('complementary',{name:AI_TEXT.panelLabel})).toBeNull())
  expect(askCalls(fetch)[0]![1]!.signal!.aborted).toBe(true)
  await act(async()=>{release(json(GENERAL_RESPONSE));await Promise.resolve()})
  const next=await openPanel()
  await within(next).findByRole('textbox',{name:AI_TEXT.questionLabel})
  expect(within(next).getByRole('button',{name:AI_TEXT.erpMode}).getAttribute('aria-pressed')).toBe('true')
  expect(within(next).queryByText(GENERAL_RESPONSE.answer.text)).toBeNull()
  expect((within(next).getByRole('textbox',{name:AI_TEXT.questionLabel}) as HTMLTextAreaElement).value).toBe('')
  expect(askCalls(fetch)).toHaveLength(1)
 })
})


describe('B1 open-record question binding', () => {
  const journalTool = { toolId: 'accounting.journal-summary.v1', version: '1', ownerModule: 'Accounting', dataClass: 'Confidential' }
  const partyTool = { toolId: 'counterparty.party-summary.v1', version: '1', ownerModule: 'counterparty', dataClass: 'Internal' }
  const instructionTool = { toolId: 'logistics.instruction-shipment-status.v1', version: '1', ownerModule: 'logistics', dataClass: 'Internal' }
  const purchaseTool = { toolId: 'purchasing.order-summary.v1', version: '1', ownerModule: 'Purchasing', dataClass: 'Internal' }
  const labelTool = { toolId: 'inventory.label-summary.v1', version: '1', ownerModule: 'Inventory', dataClass: 'Internal' }
  const planTool = { toolId: 'manufacturing.plan-summary.v1', version: '1', ownerModule: 'Manufacturing', dataClass: 'Internal' }
  const productionOrderTool = { toolId: 'manufacturing.order-summary.v1', version: '1', ownerModule: 'Manufacturing', dataClass: 'Internal' }
  const cannotAnswer = { outcome: 'cannot_answer', toolResults: [], answer: null }
  it.each([
    [`/muhasebe/fisler/${TARGET_ID}`, 'accounting.journals.detail', journalTool, 'accounting.journal.summary'],
    [`/cari/${TARGET_ID}`, 'cari.parties.detail', partyTool, 'counterparty.party.summary'],
    [`/lojistik/yukleme-talimatlari/${TARGET_ID}`, 'logistics.instructions.detail', instructionTool, 'logistics.loading-instruction.shipment-status'],
    [`/satinalma/siparisler/${TARGET_ID}`, 'purchasing.orders.detail', purchaseTool, 'purchasing.order.summary'],
    [`/stok/etiket/${TARGET_ID}`, 'inventory.stock-positions.list', labelTool, 'inventory.label.summary'],
    [`/uretim/plan/${TARGET_ID}`, 'manufacturing.plans.detail', planTool, 'manufacturing.plan.summary'],
    [`/uretim/emir/${TARGET_ID}`, 'manufacturing.orders.detail', productionOrderTool, 'manufacturing.order.summary'],
  ])('asks from %s without manual tool or JSON and never sends a UI row version', async (path, capability, tool, targetKind) => {
    const fetch = installFetch([capability], { capabilities: () => json({ ...READY, tools: [tool] }), ask: () => json(cannotAnswer) })
    renderShell(path)
    const panel = await openPanel()
    const question = await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel })
    expect(within(panel).queryByLabelText(AI_TEXT.toolLabel)).toBeNull()
    expect(within(panel).queryByLabelText(AI_TEXT.argumentsLabel)).toBeNull()
    await userEvent.type(question, 'Bu kaydı açıkla')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await within(panel).findByText(AI_TEXT.cannotAnswer)
    expect(askCalls(fetch)).toHaveLength(1)
    expect(JSON.parse(String(askCalls(fetch)[0]![1]!.body))).toEqual({ question: 'Bu kaydı açıkla', openRecordContext: { targetKind, targetId: TARGET_ID } })
  })
  it.each([
    { path: `/muhasebe/fisler/${TARGET_ID}`, capabilities: [], tools: [journalTool] },
    { path: `/muhasebe/fisler/${TARGET_ID}`, capabilities: ['accounting.journals.detail'], tools: [{ ...journalTool, version: '2' }] },
    { path: `/uretim/plan/${TARGET_ID}`, capabilities: [], tools: [planTool] },
    { path: `/uretim/plan/${TARGET_ID}`, capabilities: ['manufacturing.plans.detail'], tools: [productionOrderTool] },
    { path: `/uretim/emir/${TARGET_ID}`, capabilities: [], tools: [productionOrderTool] },
    { path: `/uretim/emir/${TARGET_ID}`, capabilities: ['manufacturing.orders.detail'], tools: [{ ...productionOrderTool, version: '2' }] },
  ])('keeps record context closed without its native capability and exact tool: %j', async ({ path, capabilities, tools }) => {
    const fetch = installFetch(capabilities, { capabilities: () => json({ ...READY, tools }) })
    renderShell(path)
    const panel = await openPanel()
    expect(await within(panel).findByText(AI_TEXT.recordContextUnavailable)).toBeTruthy()
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(askCalls(fetch)).toHaveLength(0)
  })
  it.each([
    { capabilities: [], tools: [labelTool] },
    { capabilities: ['inventory.stock-positions.list'], tools: [purchaseTool] },
    { capabilities: ['inventory.stock-positions.list'], tools: [{ ...labelTool, version: '2' }] },
  ])('keeps label record mode closed without exact native capability and tool: %j', async ({ capabilities, tools }) => {
    const fetch = installFetch(capabilities, { capabilities: () => json({ ...READY, tools }) })
    renderShell(`/stok/etiket/${TARGET_ID}`)
    const panel = await openPanel()
    expect(await within(panel).findByText(AI_TEXT.recordContextUnavailable)).toBeTruthy()
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(askCalls(fetch)).toHaveLength(0)
  })
  it.each(['actor', 'session', 'company', 'route'])('aborts a label answer on %s isolation change and hides the late response', async change => {
    let release!: (response: Response) => void
    let identity = { userId: USER_A, authenticationSessionBinding: `v1.${'a1'.repeat(32)}` }
    const fetch = installFetch(['inventory.stock-positions.list'], {
      identity: () => identity, capabilities: () => json({ ...READY, tools: [labelTool] }),
      ask: () => new Promise(resolve => { release = resolve }),
    })
    const { queryClient, router } = renderShell(`/stok/etiket/${TARGET_ID}`)
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Önceki etiket kaydı')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await waitFor(() => expect(askCalls(fetch)).toHaveLength(1))
    const signal = askCalls(fetch)[0]![1]!.signal!
    if (change === 'route') await act(async () => { await router.navigate(`/stok/etiket/${B_ID}`) })
    else if (change === 'company') {
      await userEvent.selectOptions(screen.getByRole('combobox'), B_ID)
      await waitFor(() => expect(screen.queryByRole('complementary', { name: AI_TEXT.panelLabel })).toBeNull())
    } else {
      identity = { userId: change === 'actor' ? B_ID : USER_A, authenticationSessionBinding: `v1.${'b2'.repeat(32)}` }
      await act(async () => { await queryClient.refetchQueries({ queryKey: ['shell', 'identity'] }) })
    }
    await waitFor(() => expect(signal.aborted).toBe(true))
    await act(async () => { release(json(ERP_RESPONSE)); await Promise.resolve() })
    expect(screen.queryByText(ERP_RESPONSE.answer.text)).toBeNull()
    expect(screen.queryByDisplayValue('Önceki etiket kaydı')).toBeNull()
    expect(askCalls(fetch)).toHaveLength(1)
  })
  it.each([
    { capabilities: [], tools: [purchaseTool] },
    { capabilities: ['purchasing.orders.detail'], tools: [partyTool] },
    { capabilities: ['purchasing.orders.detail'], tools: [{ ...purchaseTool, version: '2' }] },
  ])('keeps purchasing record mode closed without exact detail and tool grants: %j', async ({ capabilities, tools }) => {
    const fetch = installFetch(capabilities, { capabilities: () => json({ ...READY, tools }) })
    renderShell(`/satinalma/siparisler/${TARGET_ID}`)
    const panel = await openPanel()
    expect(await within(panel).findByText(AI_TEXT.recordContextUnavailable)).toBeTruthy()
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(askCalls(fetch)).toHaveLength(0)
  })
  it('aborts purchasing context on another order route and drops late data', async () => {
    let release!: (response: Response) => void
    const fetch = installFetch(['purchasing.orders.detail'], { capabilities: () => json({ ...READY, tools: [purchaseTool] }), ask: () => new Promise(resolve => { release = resolve }) })
    const { router } = renderShell(`/satinalma/siparisler/${TARGET_ID}`)
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Önceki satın alma kaydı')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await waitFor(() => expect(askCalls(fetch)).toHaveLength(1))
    const signal = askCalls(fetch)[0]![1]!.signal!
    await act(async () => { await router.navigate(`/satinalma/siparisler/${B_ID}`) })
    expect(signal.aborted).toBe(true)
    await act(async () => { release(json(ERP_RESPONSE)); await Promise.resolve() })
    expect(within(panel).queryByText(ERP_RESPONSE.answer.text)).toBeNull()
    expect((await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }) as HTMLTextAreaElement).value).toBe('')
    expect(askCalls(fetch)).toHaveLength(1)
  })
  it.each(['actor', 'session'])('isolates a purchasing late answer from a changed %s', async change => {
    let release!: (response: Response) => void
    let identity = { userId: USER_A, authenticationSessionBinding: `v1.${'a1'.repeat(32)}` }
    const fetch = installFetch(['purchasing.orders.detail'], {
      identity: () => identity, capabilities: () => json({ ...READY, tools: [purchaseTool] }),
      ask: () => new Promise(resolve => { release = resolve }),
    })
    const { queryClient } = renderShell(`/satinalma/siparisler/${TARGET_ID}`)
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Önceki satın alma oturumu')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await waitFor(() => expect(askCalls(fetch)).toHaveLength(1))
    const signal = askCalls(fetch)[0]![1]!.signal!
    identity = { userId: change === 'actor' ? B_ID : USER_A, authenticationSessionBinding: `v1.${'b2'.repeat(32)}` }
    await act(async () => { await queryClient.refetchQueries({ queryKey: ['shell', 'identity'] }) })
    await waitFor(() => expect(signal.aborted).toBe(true))
    await act(async () => { release(json(ERP_RESPONSE)); await Promise.resolve() })
    expect(screen.queryByText(ERP_RESPONSE.answer.text)).toBeNull()
    expect(screen.queryByDisplayValue('Önceki satın alma oturumu')).toBeNull()
    expect(askCalls(fetch)).toHaveLength(1)
  })
  it.each([
    { capabilities: [], tools: [partyTool] },
    { capabilities: ['cari.parties.detail'], tools: [READY_TOOL] },
    { capabilities: ['cari.parties.detail'], tools: [{ ...partyTool, version: '2' }] },
  ])('does not fall back to a different record/tool when detail or exact server tool is unavailable: %j', async ({ capabilities, tools }) => {
    const fetch = installFetch(capabilities, { capabilities: () => json({ ...READY, tools }) })
    renderShell(`/cari/${TARGET_ID}`)
    const panel = await openPanel()
    expect(await within(panel).findByText(AI_TEXT.recordContextUnavailable)).toBeTruthy()
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(askCalls(fetch)).toHaveLength(0)
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.generalMode }))
    expect(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel })).toBeTruthy()
  })
  it.each([`/cari/${B_ID}`, '/', `/cari/${TARGET_ID}/bilgiler`])('aborts a pending record answer and clears question on route change to %s', async nextPath => {
    let release!: (response: Response) => void
    const fetch = installFetch(['cari.parties.detail'], { capabilities: () => json({ ...READY, tools: [partyTool] }), ask: () => new Promise(resolve => { release = resolve }) })
    const { router } = renderShell(`/cari/${TARGET_ID}`)
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Eski kayıt sorusu')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await waitFor(() => expect(askCalls(fetch)).toHaveLength(1))
    const signal = askCalls(fetch)[0]![1]!.signal!
    await act(async () => { await router.navigate(nextPath) })
    expect(signal.aborted).toBe(true)
    await act(async () => { release(json(ERP_RESPONSE)); await Promise.resolve() })
    expect(within(panel).queryByText(ERP_RESPONSE.answer.text)).toBeNull()
    expect((await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }) as HTMLTextAreaElement).value).toBe('')
  })
  it('general chat on a supported record carries no record context', async () => {
    const fetch = installFetch(['cari.parties.detail'], { capabilities: () => json({ ...READY, tools: [partyTool] }), ask: () => json(GENERAL_RESPONSE) })
    renderShell(`/cari/${TARGET_ID}`)
    const panel = await openPanel()
    await within(panel).findByText(AI_TEXT.recordContextNotice, { exact: false })
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.generalMode }))
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Genel soru')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await within(panel).findByText(GENERAL_RESPONSE.answer.text)
    expect(JSON.parse(String(askCalls(fetch)[0]![1]!.body))).toEqual({ question: 'Genel soru', mode: 'general-chat' })
  })
  it.each(['mode', 'company'])('aborts a bound request on %s isolation changes and drops its late answer', async change => {
    let release!: (response: Response) => void
    const fetch = installFetch(['cari.parties.detail'], { capabilities: () => json({ ...READY, tools: [partyTool] }), ask: () => new Promise(resolve => { release = resolve }) })
    renderShell(`/cari/${TARGET_ID}`)
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Eski kayıt sorusu')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await waitFor(() => expect(askCalls(fetch)).toHaveLength(1))
    const signal = askCalls(fetch)[0]![1]!.signal!
    if (change === 'mode') await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.generalMode }))
    else {
      await userEvent.selectOptions(screen.getByRole('combobox'), B_ID)
      await waitFor(() => expect(screen.queryByRole('complementary', { name: AI_TEXT.panelLabel })).toBeNull())
    }
    expect(signal.aborted).toBe(true)
    await act(async () => { release(json(ERP_RESPONSE)); await Promise.resolve() })
    const next = change === 'mode' ? panel : await openPanel()
    expect((await within(next).findByRole('textbox', { name: AI_TEXT.questionLabel }) as HTMLTextAreaElement).value).toBe('')
    expect(within(next).queryByText(ERP_RESPONSE.answer.text)).toBeNull()
    expect(askCalls(fetch)).toHaveLength(1)
  })

  it.each(['actor', 'session'])('drops a bound late answer when the authenticated %s changes', async change => {
    let release!: (response: Response) => void
    let identity = { userId: USER_A, authenticationSessionBinding: `v1.${'a1'.repeat(32)}` }
    const fetch = installFetch(['cari.parties.detail'], {
      identity: () => identity,
      capabilities: () => json({ ...READY, tools: [partyTool] }),
      ask: () => new Promise(resolve => { release = resolve }),
    })
    const { queryClient } = renderShell(`/cari/${TARGET_ID}`)
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Önceki oturum sorusu')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await waitFor(() => expect(askCalls(fetch)).toHaveLength(1))
    const signal = askCalls(fetch)[0]![1]!.signal!
    identity = { userId: change === 'actor' ? B_ID : USER_A, authenticationSessionBinding: `v1.${'b2'.repeat(32)}` }
    await act(async () => { await queryClient.refetchQueries({ queryKey: ['shell', 'identity'] }) })
    await waitFor(() => expect(signal.aborted).toBe(true))
    await act(async () => { release(json(ERP_RESPONSE)); await Promise.resolve() })
    expect(screen.queryByText(ERP_RESPONSE.answer.text)).toBeNull()
    expect(screen.queryByDisplayValue('Önceki oturum sorusu')).toBeNull()
    expect(askCalls(fetch)).toHaveLength(1)
  })

})

it.each(['grounded','legacy','general','general-receipt','cannot-answer'] as const)('opens feedback only for an actual server-issued answer identity: %s',async variant=>{
 const answerId='dddddddd-0000-4000-8000-000000000001'
 const response=variant==='general-receipt'?{...GENERAL_RESPONSE,answer:{...GENERAL_RESPONSE.answer,answerId}}:variant==='general'?GENERAL_RESPONSE:variant==='cannot-answer'?{outcome:'cannot_answer',toolResults:[],answer:null}:variant==='grounded'?{...ERP_RESPONSE,answer:{...ERP_RESPONSE.answer,answerId}}:ERP_RESPONSE
 const fetch=installFetch([AI_PANEL_CAPABILITY],{capabilities:()=>json(READY),ask:()=>json(response),feedback:()=>json({answerId,version:'0',kind:null,reasonCode:null})})
 renderShell();const panel=await openPanel();await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
 if(variant==='general'||variant==='general-receipt')await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
 await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK soru');await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
 if(variant==='grounded'||variant==='general-receipt'){
  await within(panel).findByLabelText(FEEDBACK.kind)
  expect(fetch.mock.calls.filter(([url])=>String(url).includes(`/ai/answers/${answerId}/feedback`))).toHaveLength(1)
  expect(panel.textContent).not.toContain(answerId)
  if(variant==='general-receipt'){
   expect(within(panel).getByText(AI_TEXT.generalUngrounded)).toBeTruthy()
   expect(within(panel).queryByText(AI_TEXT.readSourcesHeading)).toBeNull()
   expect(within(panel).queryByText(AI_TEXT.citationsHeading)).toBeNull()
  }
 }else{
  await within(panel).findByText(variant==='cannot-answer'?AI_TEXT.cannotAnswer:variant==='general'?GENERAL_RESPONSE.answer.text:ERP_RESPONSE.answer.text)
  expect(within(panel).queryByRole('region',{name:FEEDBACK.heading})).toBeNull()
  expect(fetch.mock.calls.some(([url])=>String(url).includes('/ai/answers/'))).toBe(false)
 }
})

it.each([null, '', 'SENTETIK-not-a-receipt', '00000000-0000-0000-0000-000000000000',
 'dddddddd-0000-4000-8000-000000000001\n'])(
 'never fetches feedback for a malformed general-chat receipt: %s', async answerId => {
  const fetch=installFetch([AI_PANEL_CAPABILITY],{capabilities:()=>json(READY),ask:()=>json({...GENERAL_RESPONSE,answer:{...GENERAL_RESPONSE.answer,answerId}})})
  renderShell();const panel=await openPanel();await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
  await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK genel soru')
  await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
  await waitFor(()=>expect(panel.querySelector('[data-state="malformed-response"]')).not.toBeNull())
  expect(within(panel).queryByText(GENERAL_RESPONSE.answer.text)).toBeNull()
  expect(within(panel).queryByRole('region',{name:FEEDBACK.heading})).toBeNull()
  expect(fetch.mock.calls.some(([url])=>String(url).includes('/ai/answers/'))).toBe(false)
 })

it('records a general answer evaluation through the existing content-free three-field command only', async () => {
 const answerId='dddddddd-0000-4000-8000-000000000002',path=`/ai/answers/${answerId}/feedback`
 let posted=false
 const fetch=installFetch([AI_PANEL_CAPABILITY],{capabilities:()=>json(READY),
  ask:()=>json({...GENERAL_RESPONSE,answer:{...GENERAL_RESPONSE.answer,answerId}}),feedback:(_url,init)=>{
   if(init?.method==='POST'){posted=true;return json({answerId,version:'1',kind:'Accepted',reasonCode:null,originalCorrelationId:'SENTETIK-original',replayed:false})}
   return json({answerId,version:posted?'1':'0',kind:posted?'Accepted':null,reasonCode:null})
  }})
 renderShell();const panel=await openPanel();await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
 await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
 await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK özel genel soru')
 await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
 await userEvent.selectOptions(await within(panel).findByLabelText(FEEDBACK.kind),'Accepted')
 await userEvent.click(within(panel).getByRole('button',{name:FEEDBACK.save}))
 await within(panel).findByText(FEEDBACK.done,{exact:false})
 const sent=fetch.mock.calls.filter(([url,init])=>String(url).includes(path)&&init?.method==='POST')
 expect(sent).toHaveLength(1)
 expect(JSON.parse(String(sent[0]![1]!.body))).toEqual({expectedVersion:'0',kind:'Accepted',reasonCode:null})
 expect(new Headers(sent[0]![1]!.headers).get('X-Company-Id')).toBe(A_ID)
 expect(new Headers(sent[0]![1]!.headers).get('Idempotency-Key')).not.toBeNull()
 expect(askCalls(fetch)).toHaveLength(1)
 expect(JSON.parse(String(askCalls(fetch)[0]![1]!.body))).toEqual({question:'SENTETIK özel genel soru',mode:'general-chat'})
 expect(panel.textContent).not.toContain(answerId)
})

it.each(['company','actor','session','mode'] as const)('does not fetch feedback from a late general receipt after %s changes',async change=>{
 const answerId='dddddddd-0000-4000-8000-000000000003'
 let release!:(response:Response)=>void
 let identity={userId:USER_A,authenticationSessionBinding:`v1.${'a1'.repeat(32)}`}
 const fetch=installFetch([AI_PANEL_CAPABILITY],{identity:()=>identity,capabilities:()=>json(READY),
  ask:()=>new Promise<Response>(resolve=>{release=resolve}),feedback:()=>json({answerId,version:'0',kind:null,reasonCode:null})})
 const {queryClient}=renderShell();const panel=await openPanel();await within(panel).findByRole('textbox',{name:AI_TEXT.questionLabel})
 await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.generalMode}))
 await userEvent.type(within(panel).getByRole('textbox',{name:AI_TEXT.questionLabel}),'SENTETIK önceki genel soru')
 await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.submit}))
 await waitFor(()=>expect(askCalls(fetch)).toHaveLength(1))
 const signal=askCalls(fetch)[0]![1]!.signal!
 if(change==='mode')await userEvent.click(within(panel).getByRole('button',{name:AI_TEXT.erpMode}))
 else if(change==='company')await userEvent.selectOptions(screen.getByRole('combobox'),B_ID)
 else{
  identity={userId:change==='actor'?B_ID:USER_A,authenticationSessionBinding:`v1.${'b2'.repeat(32)}`}
  await act(async()=>{await queryClient.refetchQueries({queryKey:['shell','identity']})})
 }
 await waitFor(()=>expect(signal.aborted).toBe(true))
 await act(async()=>{release(json({...GENERAL_RESPONSE,answer:{...GENERAL_RESPONSE.answer,answerId}}));await Promise.resolve()})
 expect(screen.queryByText(GENERAL_RESPONSE.answer.text)).toBeNull()
 expect(screen.queryByRole('region',{name:FEEDBACK.heading})).toBeNull()
 expect(fetch.mock.calls.some(([url])=>String(url).includes('/ai/answers/'))).toBe(false)
 expect(askCalls(fetch)).toHaveLength(1)
})


describe('B4 native OTIF query fields', () => {
  const tool = { toolId: 'reporting.otif-page.v1', version: '1', ownerModule: 'Reporting', dataClass: 'Confidential' }
  const source = { targetKind: 'reporting.company.otif-page', targetId: A_ID, title: 'OTIF sayfa kaynağı',
    sourceVersion: `sha256:${'a'.repeat(64)}`, asOfUtc: '2026-11-28T08:00:00+00:00', dataClass: 'Confidential' }

  it('submits the four explicit native fields through existing Ask and renders only returned source-backed values', async () => {
    const asked: unknown[] = []
    installFetch([], { capabilities: () => json({ ...READY, tools: [tool] }), ask: (body, companyId) => {
      asked.push({ body, companyId })
      return json({ outcome: 'answered', toolResults: [{ toolId: tool.toolId, toolVersion: '1', outcome: 'succeeded',
        contentJson: JSON.stringify({ summaryScopes: [{ id: 'otifPercent', scope: 'selected-page' }], table: { summary: [{ id: 'otifPercent', value: '100' }] } }), source }],
        answer: { text: 'Seçilen sayfada OTIF 100 [1]', citations: [{ toolId: tool.toolId, toolVersion: '1',
          targetKind: source.targetKind, targetId: source.targetId, title: source.title, sourceVersion: source.sourceVersion, asOfUtc: source.asOfUtc }],
          modelDeployment: 'sentetik-yerel-model', policyVersion: 'ai.gateway-policy:1' } })
    } })
    renderShell()
    const panel = await openPanel()
    const user = userEvent.setup()
    await user.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Bu sayfanın OTIF sonucunu açıkla')
    expect(within(panel).queryByRole('textbox', { name: AI_TEXT.argumentsLabel })).toBeNull()
    fireEvent.change(within(panel).getByLabelText(QUERY.from), { target: { value: '2026-11-01' } })
    fireEvent.change(within(panel).getByLabelText(QUERY.to), { target: { value: '2026-11-28' } })
    await user.type(within(panel).getByRole('textbox', { name: QUERY.page }), '2')
    await user.type(within(panel).getByRole('textbox', { name: QUERY.pageSize }), '50')
    expect(within(panel).getByText(QUERY.scope)).toBeTruthy()
    await user.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    expect(await within(panel).findByText('Seçilen sayfada OTIF 100 [1]')).toBeTruthy()
    expect(within(panel).getByText(source.title)).toBeTruthy()
    expect(asked).toEqual([{ companyId: A_ID, body: { question: 'Bu sayfanın OTIF sonucunu açıkla', toolId: tool.toolId,
      toolVersion: '1', arguments: { from: '2026-11-01', to: '2026-11-28', page: 2, pageSize: 50 } } }])
  })

  it('does not fabricate missing dates or pagination and does not send an invalid native query', async () => {
    const fetch = installFetch([], { capabilities: () => json({ ...READY, tools: [tool] }), ask: () => json({}, 500) })
    renderShell()
    const panel = await openPanel()
    const user = userEvent.setup()
    await user.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'OTIF açıkla')
    await user.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    expect(within(panel).getByText(AI_TEXT.argumentsInvalid)).toBeTruthy()
    expect(askCalls(fetch)).toHaveLength(0)
    expect((within(panel).getByLabelText(QUERY.from) as HTMLInputElement).value).toBe('')
    expect((within(panel).getByRole('textbox', { name: QUERY.page }) as HTMLInputElement).value).toBe('')
  })

  it('keeps an unknown future OTIF schema on the existing generic tool contract', async () => {
    installFetch([], { capabilities: () => json({ ...READY, tools: [{ ...tool, version: '2' }] }) })
    renderShell()
    const panel = await openPanel()
    expect(await within(panel).findByRole('textbox', { name: AI_TEXT.argumentsLabel })).toBeTruthy()
    expect(within(panel).queryByText(QUERY.heading)).toBeNull()
  })
})


it('blocks implicit broad ERP queries on an unsupported native record, while keeping explicit general chat separate', async () => {
  const fetch = installFetch([], { capabilities: () => json(READY) })
  renderShell(`/finans/acik-kalemler/${TARGET_ID}`)
  const panel = await openPanel()
  expect(await within(panel).findByText(AI_TEXT.recordContextUnavailable)).toBeTruthy()
  expect(within(panel).queryByRole('textbox')).toBeNull()
  expect(askCalls(fetch)).toHaveLength(0)
  await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.generalMode }))
  expect(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel })).toBeTruthy()
  await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.erpMode }))
  expect(await within(panel).findByText(AI_TEXT.recordContextUnavailable)).toBeTruthy()
  expect(within(panel).queryByRole('textbox')).toBeNull()
  expect(askCalls(fetch)).toHaveLength(0)
})
