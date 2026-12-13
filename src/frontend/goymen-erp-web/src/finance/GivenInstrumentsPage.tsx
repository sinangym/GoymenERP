import { useSearchParams } from 'react-router'
import { GIVEN_INSTRUMENT_QUERY } from './capabilities'
import { isBoundUuid } from './contract'
import { GivenInstrumentIssueForm, GivenInstrumentRegister } from './GivenInstruments'

function single(values: readonly string[]): string | null {
  return values.length === 1 && isBoundUuid(values[0]) ? values[0] : null
}

/**
 * P2-f1b: the dedicated route of the given (own) cheque / note register. The shell capability opens it under
 * `finance.given-instrument.read`; the backend measures that read, and each command its own permission, on every call.
 * Entered from a Cari account (`?partyId&companyAccountId`), the issue form for that supplier account is shown above
 * the register.
 */
export function GivenInstrumentsPage() {
  const [search, setSearch] = useSearchParams()
  const selectedId = single(search.getAll(GIVEN_INSTRUMENT_QUERY))
  const partyId = single(search.getAll('partyId'))
  const companyAccountId = single(search.getAll('companyAccountId'))

  return (
    <>
      {partyId === null || companyAccountId === null ? null : (
        <GivenInstrumentIssueForm key={`${partyId}:${companyAccountId}`} party={{ partyId, companyAccountId }} />
      )}
      <GivenInstrumentRegister
        selectedId={selectedId}
        onSelect={(instrumentId) => setSearch(instrumentId === null ? {} : { [GIVEN_INSTRUMENT_QUERY]: instrumentId })}
      />
    </>
  )
}
