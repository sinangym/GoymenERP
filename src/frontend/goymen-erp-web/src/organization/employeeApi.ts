/**
 * İP-15 / FNS-D142 client — reads the company's employees and the user picker, adds an employee and records a new version
 * through the shared transport (`readJson` / `send`). The writes are 204; the screen reads again afterwards.
 */

import type { ViewOutcome } from '../shell/uiState'
import { noBody, readJson, send, type CommandContext, type CommandOutcome } from '../settings/discountLimitApi'
import {
  EMPLOYEES_PATH,
  decodeEmployeeList,
  decodeEmployeeUserChoices,
  employeeUserChoicesPath,
  employeeVersionsPath,
  type CreateEmployeeBody,
  type Employee,
  type EmployeeUserChoices,
  type RecordEmployeeBody,
} from './employeeContract'

export function fetchEmployees(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<readonly Employee[]>> {
  return readJson(EMPLOYEES_PATH, companyId, decodeEmployeeList, signal)
}

export function fetchEmployeeUserChoices(companyId: string, query: string, signal?: AbortSignal): Promise<ViewOutcome<EmployeeUserChoices>> {
  return readJson(employeeUserChoicesPath(query), companyId, decodeEmployeeUserChoices, signal)
}

export function createEmployee(context: CommandContext, body: CreateEmployeeBody, signal?: AbortSignal): Promise<CommandOutcome<true>> {
  return send<true>('POST', EMPLOYEES_PATH, context, body, 204, noBody, signal)
}

export function recordEmployeeVersion(
  context: CommandContext,
  employeeId: string,
  body: RecordEmployeeBody,
  signal?: AbortSignal,
): Promise<CommandOutcome<true>> {
  return send<true>('POST', employeeVersionsPath(employeeId), context, body, 204, noBody, signal)
}
