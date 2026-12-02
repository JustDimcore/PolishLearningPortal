import { keepPreviousData } from '@tanstack/react-query'
import { Link, useParams } from 'react-router'
import { CourseNav } from '../../features/lessons/CourseNav.tsx'
import { ContentBlocks } from '../../features/content/ContentBlocks.tsx'
import { SideColumnPlaceholder } from '../../features/content/SideColumnPlaceholder.tsx'
import { RichText } from '../../features/content/RichText.tsx'
import { format, t } from '../../i18n/index.ts'
import { ApiError } from '../../shared/api/fetcher.ts'
import { useGetExerciseSets } from '../../shared/api/generated/exercises/exercises.ts'
import { useGetCourse, useGetLesson } from '../../shared/api/generated/lessons/lessons.ts'
import type { LessonDetail, LessonLink } from '../../shared/api/generated/model'
import { PlaceholderPage } from '../PlaceholderPage.tsx'

const sectionNumber = (n: number) => String(n).padStart(2, '0')

export function LessonPage() {
  const { slug = '' } = useParams()
  // The open lesson stays on screen until the next one has loaded, so the page changes once.
  const lesson = useGetLesson(slug, { query: { placeholderData: keepPreviousData } })
  const course = useGetCourse()

  if (lesson.error instanceof ApiError && lesson.error.status === 404) {
    return <PlaceholderPage title={t.lessons.notFoundTitle} note={t.lessons.notFoundNote} />
  }

  return (
    <div className="mx-auto flex max-w-[1440px] flex-col md:flex-row">
      {course.data ? (
        <CourseNav course={course.data} currentSlug={lesson.data?.slug ?? slug} sections={lesson.data?.sections} />
      ) : (
        course.isPending && <SideColumnPlaceholder />
      )}
      <main className="min-w-0 md:flex-[999_1_640px]">
        {lesson.isPending && <p className="px-4 py-10 text-muted md:px-10">{t.lessons.loading}</p>}
        {lesson.isError && (
          <p role="alert" className="px-4 py-10 text-vermilion-dark md:px-10">
            {t.lessons.loadError}
          </p>
        )}
        {lesson.data && <LessonView lesson={lesson.data} />}
      </main>
    </div>
  )
}

function LessonView({ lesson }: { lesson: LessonDetail }) {
  return (
    <>
      <section aria-labelledby="lesson-title" className="mx-auto max-w-[880px] px-4 pt-8 md:px-10">
        <div className="kicker">
          <span>
            {format(t.lessons.position, {
              group: lesson.group.title,
              position: lesson.group.position,
              count: lesson.group.count,
            })}
          </span>
          {' · '}
          {format(t.lessons.minutes, { minutes: lesson.minutes })}
        </div>
        <h1
          id="lesson-title"
          lang="pl"
          className="mt-3 mb-0 font-display text-5xl leading-[0.95] font-black tracking-[-0.02em] uppercase md:text-6xl"
        >
          {lesson.title}
        </h1>
        <p className="mt-4 mb-0 max-w-[640px] text-[17px] leading-relaxed">
          <RichText spans={lesson.summary} />
        </p>
      </section>

      <div className="mx-auto flex max-w-[880px] flex-col gap-14 px-4 pt-12 pb-18 md:px-10">
        {lesson.sections.map((section) => (
          <section key={section.id} id={section.id} aria-labelledby={`${section.id}-title`} className="scroll-mt-4">
            <h2
              id={`${section.id}-title`}
              className="mt-0 mb-5 flex items-baseline gap-3 font-display text-[22px] font-black tracking-[-0.01em] uppercase"
            >
              <span className="text-vermilion-dark">{sectionNumber(section.number)}</span>
              {section.title}
            </h2>
            <ContentBlocks sectionId={section.id} blocks={section.blocks} />
          </section>
        ))}

        <Practice lesson={lesson} />

        {(lesson.previous || lesson.next) && (
          <nav
            aria-label={t.lessons.neighbours}
            className="grid grid-cols-[repeat(auto-fit,minmax(240px,1fr))] gap-x-10"
          >
            {lesson.previous ? <Neighbour lesson={lesson.previous} direction="previous" /> : <span />}
            {lesson.next && <Neighbour lesson={lesson.next} direction="next" />}
          </nav>
        )}
      </div>
    </>
  )
}

function Neighbour({ lesson, direction }: { lesson: LessonLink; direction: 'previous' | 'next' }) {
  const isNext = direction === 'next'
  return (
    <Link
      to={`/lessons/${lesson.slug}`}
      className={`flex flex-col gap-1 py-5 no-underline ${
        isNext ? 'items-end text-right' : ''
      }`}
    >
      <span className="kicker">{format(isNext ? t.lessons.next : t.lessons.previous, { number: lesson.number })}</span>
      <span lang="pl" className="font-display text-xl font-black uppercase">
        {lesson.title}
      </span>
      <span className="text-[15px] text-muted">{lesson.subtitle}</span>
    </Link>
  )
}

/** Call to practise, shown when the lesson has exercises. Numbered after the lesson's own sections. */
function Practice({ lesson }: { lesson: LessonDetail }) {
  const sets = useGetExerciseSets()
  const set = sets.data?.sets.find((s) => s.lesson === lesson.slug)
  if (!set) return null
  return (
    // The one coloured block on the page: torn red paper. The darker vermilion keeps body text readable on it.
    <section aria-labelledby="practice-title" className="torn bg-vermilion-dark px-7 pt-8 pb-9 text-paper">
      <h2 id="practice-title" className="m-0 flex items-baseline gap-3 font-display text-[22px] font-black tracking-[-0.01em] uppercase">
        <span>{sectionNumber(lesson.sections.length + 1)}</span>
        {t.lessons.practiceTitle}
      </h2>
      <p className="mt-2.5 mb-5 text-base leading-normal">{format(t.lessons.practiceNote, { count: set.count })}</p>
      <Link
        to={`/exercises/${lesson.slug}`}
        className="btn-pen btn-pen-light font-bold"
      >
        {t.lessons.practiceStart}
      </Link>
    </section>
  )
}
