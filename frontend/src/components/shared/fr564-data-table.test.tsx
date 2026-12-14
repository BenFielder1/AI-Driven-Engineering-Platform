import { render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { axeViolations } from '../../test/axe'
import { DataTable, type DataTableColumn } from './data-table'

interface Row {
  id: string
  title: string
  state: string
}

const rows: Row[] = [
  { id: 'a', title: 'Acme triage', state: 'Active' },
  { id: 'b', title: 'Coach', state: 'Removed' },
]
const columns: DataTableColumn<Row>[] = [
  { key: 'title', header: 'Workflow', primary: true, cell: (r) => <h2 id={`row-${r.id}`}>{r.title}</h2> },
  { key: 'state', header: 'State', cell: (r) => r.state },
]

function Table() {
  return (
    <DataTable
      caption="Workflows"
      rows={rows}
      rowKey={(r) => r.id}
      columns={columns}
      rowLabelledBy={(r) => `row-${r.id}`}
      expand={(r) => <button type="button">{`Give a value: ${r.title}`}</button>}
    />
  )
}

const narrow = globalThis.matchMedia
function atDesktop() {
  globalThis.matchMedia = (query: string) => {
    const list = narrow(query)
    Object.defineProperty(list, 'matches', { value: query.includes('48rem') })
    return list
  }
}

afterEach(() => {
  globalThis.matchMedia = narrow
})

describe('FR-564: the shared table with forms or details under a row', () => {
  it('FR564_table_expand_desktop: from 768 px the details are a full-width row under their row, both named by it', async () => {
    atDesktop()
    const { container } = render(<Table />)
    const table = screen.getByRole('table', { name: 'Workflows' })
    const body = within(table).getAllByRole('row').slice(1)
    // Row, its details, row, its details.
    expect(body).toHaveLength(4)
    const [row, details] = body
    if (!row || !details) {
      throw new Error('Missing rows')
    }
    expect(row).toHaveAccessibleName('Acme triage')
    expect(details).toHaveAttribute('data-expanded')
    expect(details).toHaveAccessibleName('Acme triage')
    expect(within(details).getByRole('cell')).toHaveAttribute('colspan', '2')
    expect(within(details).getByRole('button', { name: 'Give a value: Acme triage' })).toBeInTheDocument()
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR564_table_expand_stacked: below 768 px each card is a region named by its row, holding the row and its details', async () => {
    const { container } = render(<Table />)
    expect(screen.queryByRole('table')).not.toBeInTheDocument()
    const coach = screen.getByRole('region', { name: 'Coach' })
    expect(coach).toHaveTextContent('Removed')
    expect(within(coach).getByRole('button', { name: 'Give a value: Coach' })).toBeInTheDocument()
    expect(within(coach).queryByRole('button', { name: 'Give a value: Acme triage' })).not.toBeInTheDocument()
    expect(await axeViolations(container)).toEqual([])
  })
})
