import { useId, useState } from 'react'
import { format, t } from '../../i18n/index.ts'
import { useSearchForms } from '../../shared/api/generated/cheat-sheet/cheat-sheet.ts'
import type { ContentSection, FormHit } from '../../shared/api/generated/model'
import { useDebouncedValue } from '../../shared/useDebouncedValue.ts'
import { cellId } from '../content/cellId.ts'

const sectionNumber = (n: number) => String(n).padStart(2, '0')

/**
 * Left column of the cheat sheet: form search, table of contents and print button.
 * While a query is typed, results replace the table of contents; a result links to the matching cell.
 */
export function SheetNav({ sections }: { sections: readonly ContentSection[] }) {
  const [query, setQuery] = useState('')
  const [open, setOpen] = useState(false)
  const listId = useId()
  const term = useDebouncedValue(query.trim(), 150)
  const search = useSearchForms({ q: term }, { query: { enabled: term.length > 0 } })

  return (
    <nav
      aria-label={t.cheatsheet.sideLabel}
      data-print="hide"
      className="pen-edge-b px-4 py-3 md:pen-edge-r md:max-w-[280px] md:min-w-0 md:flex-[1_1_240px] md:pt-8 md:pr-6 md:pb-10 md:pl-10"
    >
      {/* The column divider spans the page; its content stays in view while the sheet scrolls. */}
      <div className="flex flex-col gap-3 md:sticky md:top-8 md:max-h-[calc(100vh-4rem)] md:gap-6 md:overflow-y-auto">
      <label className="block">
        <span className="kicker mb-1 block text-ink">{t.cheatsheet.searchLabel}</span>
        <input
          type="search"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder={t.cheatsheet.searchPlaceholder}
          lang="pl"
          className="h-11 w-full border-0 bg-[image:var(--pen-line-bold)] bg-[length:100%_6px] bg-bottom bg-no-repeat px-1 font-serif text-lg placeholder:text-base placeholder:text-muted focus:bg-[image:var(--pen-line-cobalt)] focus-visible:outline-none"
        />
      </label>

      {term.length > 0 ? (
        <SearchResults hits={search.data?.hits} exact={search.data?.exact ?? true} pending={search.isFetching} failed={search.isError} />
      ) : (
        <>
          <button
            type="button"
            aria-expanded={open}
            aria-controls={listId}
            onClick={() => setOpen((v) => !v)}
            className="btn-pen justify-between px-4 md:hidden"
          >
            {t.cheatsheet.tocToggle}
            <span aria-hidden="true">{open ? '▴' : '▾'}</span>
          </button>
          <div id={listId} className={`${open ? 'flex' : 'hidden'} flex-col md:flex`}>
            <div className="kicker mb-1.5">
              {t.cheatsheet.toc}
            </div>
            {sections.map((s) => (
              <a
                key={s.id}
                href={`#${s.id}`}
                onClick={() => setOpen(false)}
                className="flex items-baseline gap-2.5 py-2 text-base no-underline"
              >
                <span className="w-6 font-display text-muted">{sectionNumber(s.number)}</span>
                {s.title}
              </a>
            ))}
          </div>
          <button
            type="button"
            onClick={() => window.print()}
            className="btn-quiet hidden self-start md:inline-flex"
          >
            {t.cheatsheet.print}
          </button>
        </>
      )}
      </div>
    </nav>
  )
}

/** Consecutive hits of one section, in the order the server returned them. */
function groupBySection(hits: readonly FormHit[]) {
  const groups: { sectionId: string; sectionNumber: number; sectionTitle: string; hits: FormHit[] }[] = []
  for (const hit of hits) {
    const last = groups.at(-1)
    if (last?.sectionId === hit.sectionId) last.hits.push(hit)
    else groups.push({ sectionId: hit.sectionId, sectionNumber: hit.sectionNumber, sectionTitle: hit.sectionTitle, hits: [hit] })
  }
  return groups
}

type ResultsProps = {
  hits: readonly FormHit[] | undefined
  exact: boolean
  pending: boolean
  failed: boolean
}

function SearchResults({ hits, exact, pending, failed }: ResultsProps) {
  let status: string
  if (failed) status = t.cheatsheet.searchError
  else if (!hits) status = t.cheatsheet.searching
  else if (hits.length === 0) status = t.cheatsheet.notFound
  else status = format(exact ? t.cheatsheet.found : t.cheatsheet.similar, { count: hits.length })

  return (
    <div className="flex flex-col gap-2" aria-busy={pending}>
      <div role="status" className="kicker">
        {status}
      </div>
      {hits?.length === 0 && <p className="m-0 text-[15px] leading-normal text-muted">{t.cheatsheet.notFoundNote}</p>}
      {groupBySection(hits ?? []).map((group) => (
        <div key={group.sectionId} className="flex flex-col">
          <span className="kicker mt-2 mb-0.5">
            {sectionNumber(group.sectionNumber)} · {group.sectionTitle}
          </span>
          {group.hits.map((hit) => (
            <a
              key={`${hit.block}-${hit.row}-${hit.column}-${hit.form}`}
              href={`#${cellId(hit.sectionId, hit.block, hit.row, hit.column)}`}
              className="py-1.5 text-base no-underline"
            >
              <b lang="pl" className="font-semibold">
                {hit.form}
              </b>{' '}
              <span className="text-[15px] text-muted">— {[hit.rowLabel, hit.columnLabel].filter(Boolean).join(', ')}</span>
            </a>
          ))}
        </div>
      ))}
    </div>
  )
}
