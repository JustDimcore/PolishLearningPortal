import { useId, useState } from 'react'
import { Link, NavLink } from 'react-router'
import { format, t } from '../../i18n/index.ts'
import type { ContentSection, CourseOutline } from '../../shared/api/generated/model'

type Props = {
  course: CourseOutline
  currentSlug: string
  /** Sections of the open lesson: listed under it as the lesson plan. */
  sections?: readonly ContentSection[]
}

const sectionNumber = (n: number) => String(n).padStart(2, '0')

/** Left column of a lesson: exit button and the course contents. Collapses into a toggle below 768px. */
export function CourseNav({ course, currentSlug, sections }: Props) {
  const [open, setOpen] = useState(false)
  const listId = useId()
  const lessons = course.groups.flatMap((g) => g.lessons)
  const current = lessons.find((l) => l.slug === currentSlug)

  return (
    <nav
      aria-label={t.lessons.courseNav}
      className="pen-edge-b flex flex-wrap items-center gap-2.5 px-4 py-3 md:pen-edge-r md:max-w-[280px] md:min-w-0 md:flex-[1_1_240px] md:flex-col md:flex-nowrap md:items-stretch md:gap-6 md:pt-8 md:pr-6 md:pb-10 md:pl-10"
    >
      <Link
        to="/lessons"
        className="kicker flex h-11 flex-[1_1_140px] items-center whitespace-nowrap no-underline md:flex-none"
      >
        {t.lessons.allLessons}
      </Link>
      <button
        type="button"
        aria-expanded={open}
        aria-controls={listId}
        onClick={() => setOpen((v) => !v)}
        className="btn-pen flex-[1_1_140px] justify-between px-4 md:hidden"
      >
        {format(t.lessons.contentsToggle, { number: current?.number ?? '–', total: lessons.length })}
        <span aria-hidden="true">{open ? '▴' : '▾'}</span>
      </button>
      <div id={listId} className={`${open ? 'flex' : 'hidden'} w-full flex-col gap-6 md:flex`}>
        {course.groups.map((group) => (
          <div key={group.id}>
            <div className="kicker mb-1.5">
              {group.title}
            </div>
            {group.lessons.map((lesson) => (
              <div key={lesson.slug}>
              <NavLink
                to={`/lessons/${lesson.slug}`}
                onClick={() => setOpen(false)}
                className={({ isActive }) =>
                  `flex items-baseline gap-2.5 py-2 text-base no-underline ${
                    isActive ? 'tape -mx-3 px-3 font-semibold hover:text-ink' : ''
                  }`
                }
              >
                {({ isActive }) => (
                  <>
                    <span className={`w-5 font-display ${isActive ? 'font-bold' : 'text-muted'}`}>{lesson.number}</span>
                    <span lang="pl">{lesson.title}</span>
                  </>
                )}
              </NavLink>
              {lesson.slug === currentSlug && sections && sections.length > 0 && (
                <nav aria-label={t.lessons.plan} className="mt-1 mb-2 flex flex-col pl-7.5">
                  {sections.map((section) => (
                    <a
                      key={section.id}
                      href={`#${section.id}`}
                      onClick={() => setOpen(false)}
                      className="flex items-baseline gap-2.5 py-1 text-[15px] no-underline"
                    >
                      <span className="w-6 font-display text-[13px] font-bold text-muted">{sectionNumber(section.number)}</span>
                      {section.title}
                    </a>
                  ))}
                </nav>
              )}
              </div>
            ))}
          </div>
        ))}
      </div>
    </nav>
  )
}
