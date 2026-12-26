import { fireEvent, render, screen } from '@testing-library/react'
import { useState } from 'react'
import { describe, expect, it } from 'vitest'
import {
  CERTIFICATE_REQUESTS,
  CERTIFICATE_REQUEST_LABEL,
  isCertificateRequest,
  type CertificateRequest,
} from './certificateRequest'
import { CertificateRequestSelect, CertificateRequestText } from './CertificateRequest'
import { Field } from './Field'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const serverText = fs.readFileSync(
  path.resolve(
    nodeProcess.cwd(),
    '../../backend/BuildingBlocks/GoymenERP.BuildingBlocks/Certificates/MaterialCertificateRequestsV1.cs',
  ),
  'utf8',
)

function TwoLines() {
  const [lines, setLines] = useState<readonly CertificateRequest[]>(['NotSpecified', 'NotSpecified'])
  return (
    <>
      {lines.map((line, index) => (
        <div key={index}>
          <Field label={`${index + 1}. satır ${CERTIFICATE_REQUEST_LABEL}`}>
            {(control) => (
              <CertificateRequestSelect
                control={control}
                value={line}
                onChange={(next) => setLines((all) => all.map((old, at) => (at === index ? next : old)))}
              />
            )}
          </Field>
          <output data-testid={`line-${index + 1}`}>
            <CertificateRequestText value={line} />
          </output>
        </div>
      ))}
    </>
  )
}

describe('Certificate request (ALS-D169, SAT-D556)', () => {
  it('uses exactly the server codes, in the server order', () => {
    const server = [...serverText.matchAll(/public const string \w+ = "([^"]+)";/g)].map((match) => match[1])
    expect(server).toEqual([...CERTIFICATE_REQUESTS])
  })

  it('offers the four choices and starts on "Belirtilmedi"', () => {
    render(<TwoLines />)
    const first = screen.getByLabelText<HTMLSelectElement>('1. satır İstenen sertifika')
    expect([...first.options].map((option) => option.text)).toEqual(['Belirtilmedi', 'İstenmiyor', '3.1', '3.2'])
    expect(first.value).toBe('NotSpecified')
  })

  it('changing one line leaves the other line alone', () => {
    render(<TwoLines />)
    fireEvent.change(screen.getByLabelText('1. satır İstenen sertifika'), { target: { value: 'Type31' } })
    fireEvent.change(screen.getByLabelText('2. satır İstenen sertifika'), { target: { value: 'NotRequired' } })
    expect(screen.getByTestId('line-1').textContent).toBe('3.1')
    expect(screen.getByTestId('line-2').textContent).toBe('İstenmiyor')
  })

  it.each([null, undefined, '', '3.1', 'type31', 'toString', 31])('refuses %s instead of reading it as a choice', (value) => {
    expect(isCertificateRequest(value)).toBe(false)
  })
})
