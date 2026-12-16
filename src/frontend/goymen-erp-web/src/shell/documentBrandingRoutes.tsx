import type { RouteObject } from 'react-router'
import { CompanyDocumentBrandingPage, DocumentTemplatePage } from '../documents/DocumentBrandingPage'
import { CapabilityRoute } from './CapabilityRoute'
import { CAPABILITY, CAPABILITY_ROUTE } from './capabilities'

const templates = [
  { module: 1, prepare: CAPABILITY.documentsSalesTemplatePrepare, publish: CAPABILITY.documentsSalesTemplatePublish },
  { module: 2, prepare: CAPABILITY.documentsInventoryTemplatePrepare, publish: CAPABILITY.documentsInventoryTemplatePublish },
  { module: 3, prepare: CAPABILITY.documentsLogisticsTemplatePrepare, publish: CAPABILITY.documentsLogisticsTemplatePublish },
] as const

// IP-27 (#1189 7740303026 item 4): each template purpose is its own page under its own capability; holding one never
// opens the other's page or action.
export const documentBrandingRoutes: RouteObject[] = [
  { path: CAPABILITY_ROUTE[CAPABILITY.documentsBrandingManage].slice(1),
    element: <CapabilityRoute capability={CAPABILITY.documentsBrandingManage}><CompanyDocumentBrandingPage /></CapabilityRoute> },
  ...templates.flatMap(({ module, prepare, publish }) => [
    { path: CAPABILITY_ROUTE[prepare].slice(1),
      element: <CapabilityRoute capability={prepare}><DocumentTemplatePage module={module} mode="prepare" /></CapabilityRoute> },
    { path: CAPABILITY_ROUTE[publish].slice(1),
      element: <CapabilityRoute capability={publish}><DocumentTemplatePage module={module} mode="publish" /></CapabilityRoute> },
  ]),
]
