import { Link, useLocation } from 'react-router'
import { format, t } from '../../i18n/index.ts'
import { canSignIn } from '../account/canSignIn.ts'
import { useGetAccount } from '../../shared/api/generated/account/account.ts'
import type { LessonLink } from '../../shared/api/generated/model'
import type { PracticeSession } from '../../shared/storage/db.ts'
import { ExerciseDigest } from './ExerciseDigest.tsx'
import { score } from './exercise.ts'

type Props = {
  session: PracticeSession
  lessonTitle: string | undefined
  nextLesson: LessonLink | null | undefined
  onRepeat: (ids: string[]) => void
  onRestart: () => void
}

const primary = 'btn-pen font-bold'
const quiet = 'btn-quiet'

/** End of a session: score, the mistakes with corrections, and where to go next. */
export function SessionSummary({ session, lessonTitle, nextLesson, onRepeat, onRestart }: Props) {
  const account = useGetAccount().data
  const location = useLocation()
  const { correct } = score(session)
  const mistakes = session.exercises
    .map((exercise, index) => ({ exercise, index, result: session.results[exercise.id] }))
    .filter((m) => m.result && m.result.check.verdict !== 'correct')
  const minutes = session.finishedAt
    ? Math.max(1, Math.round((Date.parse(session.finishedAt) - Date.parse(session.startedAt)) / 60_000))
    : null

  // The actions come right under the score, so the main one is on the first screen however long the list is.
  const actions = (
    <div className="flex flex-wrap items-center gap-x-5 gap-y-3">
      {mistakes.length > 0 ? (
        <button type="button" onClick={() => onRepeat(mistakes.map((m) => m.exercise.id))} className={primary}>
          {format(t.session.repeatMistakes, { count: mistakes.length })}
        </button>
      ) : nextLesson ? (
        <Link to={`/lessons/${nextLesson.slug}`} className={primary}>
          {format(t.session.nextLesson, { title: nextLesson.title })}
        </Link>
      ) : session.lesson ? (
        <button type="button" onClick={onRestart} className={primary}>
          {t.session.newSession}
        </button>
      ) : (
        <Link to="/mistakes" className={primary}>
          {t.session.toMistakes}
        </Link>
      )}
      {/* A lesson session can be practised again; a repeat session has nothing to restart:
          the mistakes answered correctly are resolved and the rest are offered above. */}
      {session.lesson && (mistakes.length > 0 || nextLesson) && (
        <button type="button" onClick={onRestart} className={quiet}>
          {t.session.newSession}
        </button>
      )}
      {!session.lesson && mistakes.length > 0 && (
        <Link to="/mistakes" className={quiet}>
          {t.session.toMistakes}
        </Link>
      )}
      {mistakes.length > 0 && nextLesson && (
        <Link to={`/lessons/${nextLesson.slug}`} className={quiet}>
          {format(t.session.nextLesson, { title: nextLesson.title })}
        </Link>
      )}
      {session.lesson && (
        <Link to={`/lessons/${session.lesson}`} className={quiet}>
          {t.session.toLesson}
        </Link>
      )}
    </div>
  )

  return (
    <main className="min-w-0 md:flex-[999_1_640px]">
      <div className="mx-auto flex max-w-[880px] flex-col gap-12 px-4 pt-8 pb-18 md:px-10">
        <header className="flex flex-col gap-5">
          <div className="kicker">{lessonTitle ? `${t.exercises.kicker} · ${lessonTitle}` : t.exercises.kicker}</div>
          {/* The heading names the screen quietly; the score is what the eye should land on. */}
          <div>
            <h1 className="m-0 font-display text-base font-bold tracking-[0.06em] uppercase">{t.session.summaryTitle}</h1>
            <div className="mt-2 flex flex-wrap items-baseline gap-x-6 gap-y-1">
              <div className="font-display text-6xl leading-none font-black">
                {correct}
                <span className="text-muted"> / {session.exercises.length}</span>{' '}
                <span className="text-base font-medium tracking-[0.06em] uppercase">{t.session.score}</span>
              </div>
              <div className="text-muted">
                {format(t.session.mistakesCount, { count: mistakes.length })}
                {minutes !== null && ` · ${format(t.session.minutes, { minutes })}`}
              </div>
            </div>
          </div>
          {actions}
        </header>

        <section aria-labelledby="summary-mistakes">
          <h2 id="summary-mistakes" className="kicker mt-0 mb-5">
            {t.session.mistakesTitle}
          </h2>
          {mistakes.length === 0 ? (
            <p className="m-0 text-muted">{t.session.noMistakes}</p>
          ) : (
            <>
              <ul className="m-0 flex list-none flex-col gap-5 p-0">
                {mistakes.map(({ exercise, index, result }) => (
                  <li key={exercise.id} className="flex flex-wrap gap-x-6 gap-y-1">
                    <span className="kicker flex-[0_0_120px] pt-1">{format(t.session.taskNumber, { number: index + 1 })}</span>
                    <span className="min-w-0 flex-[1_1_300px]">
                      <ExerciseDigest exercise={exercise} check={result!.check} />
                    </span>
                  </li>
                ))}
              </ul>
              <p className="mt-5 mb-0 text-[15px] text-muted">
                <span aria-hidden="true" className="font-sans">↳ </span>
                {t.session.mistakesNote}
              </p>
            </>
          )}
        </section>

        {account && !account.signedIn && canSignIn(account) && (
          <p className="m-0 text-[15px] text-muted">
            <span aria-hidden="true" className="font-sans">↳ </span>
            {t.account.summaryNote}{' '}
            <Link to="/login" state={{ from: location.pathname + location.search }}>
              {t.account.summaryLink}
            </Link>
          </p>
        )}
      </div>
    </main>
  )
}
