import type { AiAgentAutonomy, AiAgentStatus, AiAgentTrigger } from './aiAgentsContract'

/** AI-D82 "Dijital Ekip" texts (Turkish, one place). */
export const DIGITAL_TEAM_TEXT = {
  tab: 'Dijital Ekip',
  heading: 'Dijital Ekip',
  stateSubject: 'Dijital Ekip',
  intro:
    'Ajanlar yalnız taslak, öneri, görev ve bildirim hazırlar; kaydı siz yaparsınız, onayı yetkili kişi verir. ' +
    'Kapalı bir ajanın işi, ekranların normal formuyla sürer.',
  aiOff: 'AI şu an kapalı. Bütün ekranlar normal formla çalışır.',
  empty: 'Size açılmış ajan yok. Ajanlar kendi biriminin rollerine açılır.',
  notRecordedYet: 'Kuyruk, son işler ve kabul oranı henüz kaydedilmiyor; bu ekranda gösterilmez.',
  responsible: 'Sorumlu yetki',
  triggers: 'Tetikleyiciler',
  autonomy: 'Hazırladığı işler',
  tools: 'İzinli araçlar',
  noTools: 'Yok',
  cardVersion: 'Kart sürümü',
  status: 'Durum',
  details: 'Ayrıntılar',
  pagerLabel: 'Dijital Ekip sayfaları',
  previousPage: 'Önceki',
  nextPage: 'Sonraki',
  pageStatus: (page: number, pageCount: number) => `Sayfa ${page} / ${pageCount}`,
} as const

export const DIGITAL_TEAM_STATUS_LABEL: Readonly<Record<AiAgentStatus, string>> = {
  open: 'Açık',
  ai_off: 'AI kapalı',
  agent_off: 'Ajan kapalı',
  security_tests_missing: 'Güvenlik testi bekliyor',
}

export const DIGITAL_TEAM_AUTONOMY_LABEL: Readonly<Record<AiAgentAutonomy, string>> = {
  Draft: 'Taslak',
  Suggestion: 'Öneri',
  Task: 'Görev',
  Notification: 'Bildirim',
}

export const DIGITAL_TEAM_TRIGGER_LABEL: Readonly<Record<AiAgentTrigger, string>> = {
  UserMessage: 'Kullanıcı mesajı',
  InboundChannel: 'Gelen e-posta veya mesaj',
  WorkEvent: 'İş olayı',
  ScheduledReview: 'Zamanlanmış gözden geçirme',
}
