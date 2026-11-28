import { useQuery } from '@tanstack/react-query'
import { useId, useState } from 'react'
import { Link } from 'react-router'
import { ExerciseDigest } from '../../features/exercises/ExerciseDigest.tsx'
import { useStartRepeat } from '../../features/exercises/useStartRepeat.ts'
import { format, t } from '../../i18n/index.ts'
import { useGetCourse } from '../../shared/api/generated/lessons/lessons.ts'
import { listMistakes, type Mistake } from '../../shared/storage/db.ts'

const primary =
  'inline-flex h-[42px] cursor-pointer items-center border-[1.5px] border-ink bg-ink px-5 font-display text-sm tracking-[0.06em] text-paper uppercase no-underline hover:text-paper'
const quiet =
  'inline-flex cursor-pointer items-center border-0 bg-transparent p-0 font-display text-sm tracking-[0.06em] text-muted uppercase underline underline-offset-4 hover:text-ink'

const sectionNumber = (n: number) => String(n).padStart(2, '0')
const dateFormat = new Intl.DateTimeFormat('ru', { day: 'numeric', month: 'long' })

/**
 * "My mistakes": exercises answered wrongly, grouped by lesson in course order, with one-click repetition.
 * Data comes from the browser (IndexedDB); a correct answer in any later session marks a mistake resolved.
 */
export function MistakesPage() {
  const mistakes = useQuery({ queryKey: ['local', 'mistakes'], queryFn: listMistakes, staleTime: 0 })
  const course = useGetCourse()
  const startRepeat = useStartRepeat()
  const [showResolved, setShowResolved] = useState(false)
  const resolvedId = useId()

  const all = mistakes.data ?? []
  const open = all.filter((m) => !m.resolved)
  const resolved = all.filter((m) => m.resolved)

  // Lessons in course order; a mistake from a lesson no longer in the course goes last.
  const lessons = course.data?.groups.flatMap((g) => g.lessons) ?? []
  const lessonOrder = (slug: string) => {
    const index = lessons.findIndex((l) => l.slug === slug)
    return index === -1 ? Number.MAX_SAFE_INTEGER : index
  }
  const groups = [...new Set(open.map((m) => m.lesson))]
    .sort((a, b) => lessonOrder(a) - lessonOrder(b))
    .map((slug) => ({
      slug,
      title: lessons.find((l) => l.slug === slug)?.title ?? t.mistakes.lessonUnknown,
      items: open.filter((m) => m.lesson === slug).sort((a, b) => b.lastAt.localeCompare(a.lastAt)),
    }))

  const repeat = (items: Mistake[]) => void startRepeat(items.map((m) => m.exerciseId))

  return (
    <main className="mx-auto flex max-w-[880px] flex-col gap-12 px-4 pt-10 pb-18 md:px-10">
      <header>
        <div className="kicker">{t.mistakes.kicker}</div>
        <h1 className="mt-2 mb-0 font-display text-4xl leading-tight font-bold tracking-tight uppercase">{t.nav.mistakes}</h1>
        <p className="mt-3 mb-0 max-w-[600px] text-[17px] leading-relaxed text-muted">{t.mistakes.intro}</p>
        {all.length > 0 && (
          <div className="mt-6 flex flex-wrap items-center gap-x-6 gap-y-3">
            {open.length > 0 && (
              <button type="button" onClick={() => repeat(open)} className={primary}>
                {format(t.mistakes.repeatAll, { count: open.length })}
              </button>
            )}
            <span className="text-[15px] text-muted">{format(t.mistakes.stats, { open: open.length, resolved: resolved.length })}</span>
          </div>
        )}
      </header>

      {mistakes.isPending && <p className="m-0 text-muted">{t.mistakes.loading}</p>}

      {mistakes.data && all.length === 0 && (
        <section aria-labelledby="mistakes-empty" className="border-[1.5px] border-ink bg-surface px-6 py-5">
          <h2 id="mistakes-empty" className="m-0 font-display text-xl font-bold uppercase">
            {t.mistakes.emptyTitle}
          </h2>
          <p className="mt-2 mb-4 text-[15px]">{t.mistakes.emptyNote}</p>
          <Link to="/exercises" className={primary}>
            {t.mistakes.toExercises}
          </Link>
        </section>
      )}

      {mistakes.data && all.length > 0 && open.length === 0 && <p className="m-0 text-[17px]">{t.mistakes.allResolvedNote}</p>}

      {groups.map((group, index) => (
        <section key={group.slug} aria-labelledby={`mistakes-${group.slug}`}>
          <div className="mb-4 flex flex-wrap items-baseline justify-between gap-x-6 gap-y-2">
            <h2 id={`mistakes-${group.slug}`} className="m-0 flex items-baseline gap-3 font-display text-xl font-bold uppercase">
              <span className="text-vermilion-dark">{sectionNumber(index + 1)}</span>
              <span lang="pl">{group.title}</span>
            </h2>
            <button type="button" onClick={() => repeat(group.items)} className={quiet}>
              {format(t.mistakes.repeatLesson, { count: group.items.length })}
            </button>
          </div>
          <MistakeList items={group.items} />
        </section>
      ))}

      {resolved.length > 0 && (
        <section aria-label={t.mistakes.resolvedTitle}>
          <button
            type="button"
            aria-expanded={showResolved}
            aria-controls={resolvedId}
            onClick={() => setShowResolved((v) => !v)}
            className={quiet}
          >
            {format(t.mistakes.resolvedToggle, { count: resolved.length })} <span aria-hidden="true">{showResolved ? '▴' : '▾'}</span>
          </button>
          <div id={resolvedId} hidden={!showResolved} className="mt-4 opacity-70">
            <MistakeList items={resolved} />
          </div>
        </section>
      )}
    </main>
  )
}

function MistakeList({ items }: { items: Mistake[] }) {
  return (
    <ul className="m-0 list-none border-t-[1.5px] border-ink p-0">
      {items.map((m) => (
        <li key={m.exerciseId} className="flex flex-wrap gap-x-6 gap-y-1 border-b border-hairline py-3">
          <span className="min-w-0 flex-[1_1_360px]">
            <ExerciseDigest exercise={m.exercise} check={m.check} />
          </span>
          <span className="flex-[0_0_auto] text-sm text-muted">
            {format(t.mistakes.times, { count: m.count })} · {format(t.mistakes.lastAt, { date: dateFormat.format(new Date(m.lastAt)) })}
          </span>
        </li>
      ))}
    </ul>
  )
}
