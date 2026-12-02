import { useId, useState } from 'react'
import { Link } from 'react-router'
import { format, t } from '../../i18n/index.ts'
import type { PracticeSession } from '../../shared/storage/db.ts'

type Props = {
  session: PracticeSession
  current: number
  onSelect: (index: number) => void
}

// One muted mark per outcome: the list is a map of the session, not a second verdict, so no red here.
const mark = { correct: '✓', almost: '≈', skipped: '–', wrong: '✕', pending: '?' } as const
const status = {
  correct: t.session.statusCorrect,
  almost: t.session.statusAlmost,
  skipped: t.session.statusSkipped,
  wrong: t.session.statusWrong,
  pending: t.session.statusPending,
} as const

/** Left column of a session: exit link and the list of exercises with their results. */
export function SessionNav({ session, current, onSelect }: Props) {
  const [open, setOpen] = useState(false)
  const listId = useId()
  const back = session.lesson
    ? { to: `/lessons/${session.lesson}`, label: t.session.backToLesson }
    : { to: '/exercises', label: t.session.backToList }

  return (
    <nav
      aria-label={t.session.navLabel}
      className="pen-edge-b flex flex-wrap items-center gap-2.5 px-4 py-3 md:pen-edge-r md:max-w-[280px] md:min-w-0 md:flex-[1_1_240px] md:flex-col md:flex-nowrap md:items-stretch md:gap-6 md:pt-8 md:pr-6 md:pb-10 md:pl-10"
    >
      <Link
        to={back.to}
        className="kicker flex h-11 flex-[1_1_140px] items-center whitespace-nowrap no-underline md:flex-none"
      >
        {back.label}
      </Link>
      <button
        type="button"
        aria-expanded={open}
        aria-controls={listId}
        onClick={() => setOpen((v) => !v)}
        className="btn-pen flex-[1_1_140px] justify-between px-4 md:hidden"
      >
        {current >= 0 ? format(t.session.listToggleCurrent, { number: current + 1, total: session.exercises.length }) : t.session.listToggle}
        <span aria-hidden="true">{open ? '▴' : '▾'}</span>
      </button>
      <div id={listId} className={`${open ? 'flex' : 'hidden'} w-full flex-col md:flex`}>
        <div className="kicker mb-1.5">
          {format(t.session.listTitle, { count: session.exercises.length })}
        </div>
        {session.exercises.map((exercise, index) => {
          const result = session.results[exercise.id]
          const isCurrent = index === current
          const content = (
            <>
              <span className={`w-6 font-display ${isCurrent ? '' : 'text-muted'}`}>{index + 1}</span>
              <span className="flex-1">{t.session.type[exercise.type]}</span>
              {result && (
                <>
                  <span aria-hidden="true" className="w-4 text-center text-muted">
                    {mark[result.check.verdict]}
                  </span>
                  <span className="sr-only">{status[result.check.verdict]}</span>
                </>
              )}
            </>
          )
          const base = 'flex items-baseline gap-2.5 py-2 text-left text-base'
          // Answered exercises can be reopened to read the verdict again; later ones are not reachable yet.
          return result || isCurrent ? (
            <button
              key={exercise.id}
              type="button"
              aria-current={isCurrent ? 'step' : undefined}
              onClick={() => {
                onSelect(index)
                setOpen(false)
              }}
              className={`${base} cursor-pointer border-0 font-serif ${
                isCurrent ? 'tape -mx-3 px-3 font-semibold text-ink' : 'bg-transparent text-ink'
              }`}
            >
              {content}
            </button>
          ) : (
            <div key={exercise.id} className={`${base} text-muted`}>
              {content}
            </div>
          )
        })}
      </div>
    </nav>
  )
}
