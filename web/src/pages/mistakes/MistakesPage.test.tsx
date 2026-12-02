import 'fake-indexeddb/auto'
import { IDBFactory } from 'fake-indexeddb'
import { fireEvent, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { format, t } from '../../i18n/index.ts'
import type { CheckResponse, CourseOutline, Exercise } from '../../shared/api/generated/model'
import { finishSession, resetConnection } from '../../shared/storage/db.ts'
import { renderRoutes, stubApi } from '../../test/render.tsx'
import { MistakesPage } from './MistakesPage.tsx'

const text = (value: string) => [{ text: value, marks: [] }]

const course: CourseOutline = {
  groups: [
    {
      id: 'cases',
      title: 'Cases',
      lessons: [
        { slug: 'mianownik', number: 1, title: 'Mianownik', subtitle: 's' },
        { slug: 'dopelniacz', number: 2, title: 'Dopełniacz', subtitle: 's' },
      ],
    },
  ],
}

const exercise = (id: string, lesson: string): Exercise => ({
  type: 'fill-gap',
  id,
  lesson,
  instruction: 'Fill',
  translation: null,
  base: 'base',
  sentence: { before: text(`${id} `), hasGap: true, after: text('.') },
})

const check = (verdict: CheckResponse['verdict']): CheckResponse => ({
  verdict,
  answers: [{ given: 'given', expected: 'expected', verdict, letters: [] }],
  explanation: [],
  details: null,
  canExplain: false,
})

async function finish(lesson: string, results: Record<string, CheckResponse['verdict']>) {
  await finishSession({
    key: `lesson:${lesson}`,
    lesson,
    exercises: Object.keys(results).map((id) => exercise(id, lesson)),
    results: Object.fromEntries(Object.entries(results).map(([id, v]) => [id, { answers: ['given'], check: check(v), at: '2026-11-20T10:00:00Z' }])),
    startedAt: '2026-11-20T09:50:00Z',
  })
}

function renderPage() {
  return renderRoutes(
    [
      { path: '/mistakes', element: <MistakesPage /> },
      { path: '/exercises/repeat', element: <p>repeat page</p> },
    ],
    '/mistakes',
  )
}

describe('MistakesPage', () => {
  beforeEach(async () => {
    await resetConnection()
    globalThis.indexedDB = new IDBFactory()
    stubApi({ '/api/lessons': course })
  })
  afterEach(() => vi.unstubAllGlobals())

  it('invites to practise when there are no mistakes', async () => {
    renderPage()

    expect(await screen.findByRole('heading', { level: 2, name: t.mistakes.emptyTitle })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: t.mistakes.toExercises })).toHaveAttribute('href', '/exercises')
  })

  it('groups open mistakes by lesson in course order and hides resolved ones', async () => {
    await finish('dopelniacz', { 'd-1': 'wrong', 'd-2': 'almost' })
    await finish('mianownik', { 'm-1': 'wrong', 'm-2': 'wrong' })
    await finish('mianownik', { 'm-2': 'correct' })

    renderPage()

    const headings = await screen.findAllByRole('heading', { level: 2 })
    expect(headings.map((h) => h.textContent)).toEqual(['01Mianownik', '02Dopełniacz'])
    expect(screen.getByText(format(t.mistakes.stats, { open: 3, resolved: 1 }))).toBeInTheDocument()

    const resolvedToggle = screen.getByRole('button', { name: new RegExp(format(t.mistakes.resolvedToggle, { count: 1 })) })
    expect(resolvedToggle).toHaveAttribute('aria-expanded', 'false')
    fireEvent.click(resolvedToggle)
    expect(within(screen.getByRole('region', { name: t.mistakes.resolvedTitle })).getByText('m-2', { exact: false })).toBeVisible()
  })

  it('starts a repeat session with all open mistakes', async () => {
    await finish('dopelniacz', { 'd-1': 'wrong', 'd-2': 'correct' })

    renderPage()
    fireEvent.click(await screen.findByRole('button', { name: format(t.mistakes.repeatAll, { count: 1 }) }))

    expect(await screen.findByText('repeat page')).toBeInTheDocument()
  })
})
