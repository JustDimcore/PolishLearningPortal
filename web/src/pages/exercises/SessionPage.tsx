import { useState } from 'react'
import { useParams, useSearchParams } from 'react-router'
import { SideColumnPlaceholder } from '../../features/content/SideColumnPlaceholder.tsx'
import { ExerciseCard } from '../../features/exercises/ExerciseCard.tsx'
import { firstOpen } from '../../features/exercises/exercise.ts'
import { SessionNav } from '../../features/exercises/SessionNav.tsx'
import { SessionSummary } from '../../features/exercises/SessionSummary.tsx'
import { NothingToRepeat, usePracticeSession } from '../../features/exercises/usePracticeSession.ts'
import { REPEAT_KEY, useStartRepeat } from '../../features/exercises/useStartRepeat.ts'
import { format, t } from '../../i18n/index.ts'
import { ApiError } from '../../shared/api/fetcher.ts'
import { useGetCourse } from '../../shared/api/generated/lessons/lessons.ts'
import { PlaceholderPage } from '../PlaceholderPage.tsx'

/**
 * A practice session: /exercises/:lesson for a lesson, /exercises/repeat?ids=… for chosen exercises.
 * The session is kept in the browser, so leaving and coming back resumes it.
 */
export function SessionPage() {
  const { lesson } = useParams()
  const [search] = useSearchParams()
  const key = lesson ? `lesson:${lesson}` : REPEAT_KEY
  const session = usePracticeSession(key, lesson ? { lesson } : { ids: search.get('ids') ?? '' })
  const course = useGetCourse()
  const startRepeat = useStartRepeat()

  // null: follow the first unanswered exercise; a number: an exercise the learner reopened from the list.
  const [selected, setSelected] = useState<number | null>(null)
  // A session finished in an earlier visit opens on its summary; one finished just now first shows the last verdict.
  const [showSummary, setShowSummary] = useState(false)
  const [answeredHere, setAnsweredHere] = useState(false)

  if (session.error instanceof NothingToRepeat) {
    return <PlaceholderPage title={t.session.nothingToRepeatTitle} note={t.session.nothingToRepeatNote} />
  }
  if (session.error instanceof ApiError && session.error.status < 500) {
    return <PlaceholderPage title={t.session.notFound} note="" />
  }
  if (session.isPending || !session.data) {
    return (
      <div className="mx-auto flex max-w-[1440px] flex-col md:flex-row">
        <SideColumnPlaceholder />
        <main className="min-w-0 md:flex-[999_1_640px]">
          <p
            role={session.isError ? 'alert' : undefined}
            className={`mx-auto my-0 max-w-[880px] px-4 pt-8 md:px-10 ${session.isError ? 'text-vermilion-dark' : 'text-muted'}`}
          >
            {session.isError ? t.session.startError : t.exercises.loading}
          </p>
        </main>
      </div>
    )
  }

  const data = session.data
  const lessons = course.data?.groups.flatMap((g) => g.lessons) ?? []
  const lessonIndex = lessons.findIndex((l) => l.slug === data.lesson)
  const lessonTitle = lessonIndex >= 0 ? lessons[lessonIndex].title : undefined

  if (data.finishedAt && selected === null && (showSummary || !answeredHere)) {
    return (
      <div className="mx-auto flex max-w-[1440px] flex-col md:flex-row">
        <SessionNav session={data} current={-1} onSelect={(i) => setSelected(i)} />
        <SessionSummary
          session={data}
          lessonTitle={lessonTitle}
          nextLesson={lessonIndex >= 0 ? (lessons[lessonIndex + 1] ?? null) : undefined}
          onRestart={() => {
            setShowSummary(false)
            setAnsweredHere(false)
            void session.restart()
          }}
          onRepeat={(ids) => void startRepeat(ids)}
        />
      </div>
    )
  }

  const open = firstOpen(data)
  const current = selected ?? (open === -1 ? data.exercises.length - 1 : open)
  const exercise = data.exercises[current]

  function next() {
    setSelected(null)
    const remaining = firstOpen(data)
    if (remaining === -1) setShowSummary(true)
  }

  return (
    <div className="mx-auto flex max-w-[1440px] flex-col md:flex-row">
      <SessionNav session={data} current={current} onSelect={(i) => setSelected(i === firstOpen(data) ? null : i)} />
      <main className="min-w-0 md:flex-[999_1_640px]">
        <div className="mx-auto flex max-w-[880px] flex-col gap-8 px-4 pt-8 pb-18 md:px-10">
          <div className="kicker">
            {lessonTitle
              ? format(t.session.kicker, { lesson: lessonTitle, number: current + 1, total: data.exercises.length })
              : format(t.session.kickerRepeat, { number: current + 1, total: data.exercises.length })}
          </div>
          <ExerciseCard
            key={exercise.id}
            exercise={exercise}
            result={data.results[exercise.id]}
            onSubmit={async (answers, signal) => {
              // Stay on this exercise to show the verdict; "Next" moves on.
              setSelected(current)
              await session.answer(exercise, answers, signal)
              setAnsweredHere(true)
            }}
            onNext={next}
            isLast={open === -1}
          />
        </div>
      </main>
    </div>
  )
}
