import 'fake-indexeddb/auto'
import { IDBFactory } from 'fake-indexeddb'
import { fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { format, t } from '../../i18n/index.ts'
import type { CheckResponse, SessionResponse } from '../../shared/api/generated/model'
import { finishSession, resetConnection } from '../../shared/storage/db.ts'
import { renderRoutes } from '../../test/render.tsx'
import { SessionPage } from './SessionPage.tsx'

const text = (value: string) => [{ text: value, marks: [] }]

const session: SessionResponse = {
  lesson: 'dopelniacz',
  exercises: [
    {
      type: 'fill-gap',
      id: 'e1',
      lesson: 'dopelniacz',
      instruction: 'Fill the gap',
      translation: null,
      base: 'sklep',
      sentence: { before: text('Idę do '), hasGap: true, after: text('.') },
    },
    {
      type: 'multiple-choice',
      id: 'e2',
      lesson: 'dopelniacz',
      instruction: 'Pick one',
      translation: null,
      prompt: { before: text('Nie mam '), hasGap: true, after: text('.') },
      options: ['czasu', 'czas'],
    },
  ],
}

const wrong: CheckResponse = {
  verdict: 'wrong',
  answers: [{ given: 'sklepa', expected: 'sklepu', verdict: 'wrong', letters: [] }],
  explanation: text('Because.'),
  details: null,
  canExplain: true,
}
const right: CheckResponse = {
  verdict: 'correct',
  answers: [{ given: 'czasu', expected: 'czasu', verdict: 'correct', letters: [] }],
  explanation: text('Yes.'),
  details: null,
  canExplain: false,
}
const pending: CheckResponse = {
  verdict: 'pending',
  answers: [{ given: 'Mleka nie mam', expected: 'Nie mam mleka.', verdict: 'pending', letters: [] }],
  explanation: text('Genitive after nie.'),
  details: null,
  canExplain: false,
}

function stubServer() {
  const fetchMock = vi.fn((url: string) => {
    const body =
      url.startsWith('/api/exercises/session') ? session
      : url === '/api/exercises/e1/check' ? wrong
      : url === '/api/exercises/e2/check' ? right
      : url === '/api/exercises/t1/check' ? pending
      : { groups: [] }
    return Promise.resolve(new Response(JSON.stringify(body)))
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

const renderSession = () => renderRoutes([{ path: '/exercises/:lesson', element: <SessionPage /> }], '/exercises/dopelniacz')

describe('SessionPage', () => {
  beforeEach(async () => {
    await resetConnection()
    globalThis.indexedDB = new IDBFactory()
  })
  afterEach(() => vi.unstubAllGlobals())

  it('shows the verdict in place and moves on only on "Next"', async () => {
    stubServer()
    renderSession()

    fireEvent.change(await screen.findByLabelText(t.session.answerLabel), { target: { value: 'sklepa' } })
    fireEvent.click(screen.getByRole('button', { name: t.session.check }))

    expect(await screen.findByText(t.session.resultWrong)).toBeInTheDocument()
    expect(screen.getByRole('heading', { level: 1, name: 'Fill the gap' })).toBeInTheDocument()
    expect(screen.getByText('sklepu')).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: t.session.next }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Pick one' })).toBeInTheDocument()
  })

  it('ends with a summary listing the mistakes', async () => {
    stubServer()
    renderSession()

    fireEvent.change(await screen.findByLabelText(t.session.answerLabel), { target: { value: 'sklepa' } })
    fireEvent.click(screen.getByRole('button', { name: t.session.check }))
    fireEvent.click(await screen.findByRole('button', { name: t.session.next }))

    // Picking an option checks it right away.
    fireEvent.click(await screen.findByRole('button', { name: 'czasu' }))
    fireEvent.click(await screen.findByRole('button', { name: t.session.finish }))

    expect(await screen.findByRole('heading', { level: 1, name: t.session.summaryTitle })).toBeInTheDocument()
    expect(screen.getByText(format(t.session.mistakesCount, { count: 1 }), { exact: false })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: format(t.session.repeatMistakes, { count: 1 }) })).toBeInTheDocument()
  })

  it('resumes a stored session instead of starting a new one', async () => {
    const fetchMock = stubServer()
    const first = renderSession()
    await screen.findByLabelText(t.session.answerLabel)
    first.unmount()

    renderSession()
    await screen.findByLabelText(t.session.answerLabel)

    await waitFor(() =>
      expect(fetchMock.mock.calls.filter(([url]) => String(url).startsWith('/api/exercises/session'))).toHaveLength(1),
    )
  })

  it('types Polish letters into the answer at the caret', async () => {
    stubServer()
    renderSession()

    const input = await screen.findByLabelText<HTMLInputElement>(t.session.answerLabel)
    fireEvent.change(input, { target: { value: 'kobita' } })
    input.focus()
    input.setSelectionRange(5, 5)
    fireEvent.click(screen.getByRole('button', { name: format(t.session.insertLetter, { letter: 'ę' }) }))

    expect(input).toHaveValue('kobitęa')
  })

  it('explains an empty answer instead of checking it', async () => {
    const fetchMock = stubServer()
    renderSession()

    const input = await screen.findByLabelText(t.session.answerLabel)
    fireEvent.click(screen.getByRole('button', { name: t.session.check }))

    expect(screen.getByText(t.session.missingAnswer)).toBeInTheDocument()
    expect(input).toHaveAccessibleDescription(t.session.missingAnswer)
    expect(fetchMock.mock.calls.some(([url]) => String(url).endsWith('/check'))).toBe(false)
  })

  it('makes the letter row a single Tab stop navigated with arrows', async () => {
    stubServer()
    renderSession()

    const group = await screen.findByRole('group', { name: t.session.letters })
    const letters = Array.from(group.querySelectorAll('button'))
    expect(letters.filter((b) => b.tabIndex === 0)).toHaveLength(1)

    letters[0].focus()
    fireEvent.keyDown(letters[0], { key: 'ArrowRight' })

    expect(letters[1]).toHaveFocus()
    expect(letters[1].tabIndex).toBe(0)
  })

  it('starts a fresh session when coming back after finishing one', async () => {
    const fetchMock = stubServer()
    const first = renderSession()

    fireEvent.change(await screen.findByLabelText(t.session.answerLabel), { target: { value: 'sklepa' } })
    fireEvent.click(screen.getByRole('button', { name: t.session.check }))
    fireEvent.click(await screen.findByRole('button', { name: t.session.next }))
    fireEvent.click(await screen.findByRole('button', { name: 'czasu' }))
    fireEvent.click(await screen.findByRole('button', { name: t.session.finish }))
    await screen.findByRole('heading', { level: 1, name: t.session.summaryTitle })
    first.unmount()

    renderSession()

    expect(await screen.findByLabelText(t.session.answerLabel)).toHaveValue('')
    expect(screen.queryByRole('heading', { level: 1, name: t.session.summaryTitle })).not.toBeInTheDocument()
    expect(fetchMock.mock.calls.filter(([url]) => String(url).startsWith('/api/exercises/session'))).toHaveLength(2)
  })

  it('shows only the correct answer for a mistake and asks Claude nothing by itself', async () => {
    const fetchMock = stubServer()
    renderSession()

    fireEvent.change(await screen.findByLabelText(t.session.answerLabel), { target: { value: 'sklepa' } })
    fireEvent.click(screen.getByRole('button', { name: t.session.check }))

    expect(await screen.findByText('sklepu')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: t.session.explainMore })).toBeInTheDocument()
    expect(fetchMock.mock.calls.filter(([url]) => String(url).includes('/explanation'))).toHaveLength(0)
  })

  it('shows the details of the answer and no "Explain more" when the server has them', async () => {
    const fetchMock = stubServer()
    const explained = { ...wrong, details: text('Wrong ending for sklep.'), canExplain: false }
    fetchMock.mockImplementation((url: string) =>
      Promise.resolve(
        new Response(
          JSON.stringify(
            url.startsWith('/api/exercises/session') ? session
            : url === '/api/exercises/e1/check' ? explained
            : { groups: [] },
          ),
        ),
      ),
    )
    renderSession()

    fireEvent.change(await screen.findByLabelText(t.session.answerLabel), { target: { value: 'sklepa' } })
    fireEvent.click(screen.getByRole('button', { name: t.session.check }))

    expect(await screen.findByText('Wrong ending for sklep.')).toBeInTheDocument()
    expect(screen.getByText('Because.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t.session.explainMore })).not.toBeInTheDocument()
  })

  it('shows a translation that cannot be judged yet as pending, with the reference', async () => {
    stubServer()
    session.exercises.unshift({
      type: 'translation',
      id: 't1',
      lesson: 'dopelniacz',
      instruction: 'Translate',
      translation: null,
      source: 'Source sentence.',
    })
    try {
      renderSession()

      const input = await screen.findByLabelText(t.session.translationLabel)
      fireEvent.change(input, { target: { value: 'Mleka nie mam' } })
      fireEvent.click(screen.getByRole('button', { name: t.session.check }))

      expect(await screen.findByText(t.session.resultPending)).toBeInTheDocument()
      expect(screen.getByText(t.session.pendingNote)).toBeInTheDocument()
      expect(screen.getByText('Nie mam mleka.')).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: t.session.explainMore })).not.toBeInTheDocument()
    } finally {
      session.exercises.shift()
    }
  })

  it('moves the focus to "Next" after the check, so Enter continues', async () => {
    stubServer()
    renderSession()

    fireEvent.change(await screen.findByLabelText(t.session.answerLabel), { target: { value: 'sklepa' } })
    fireEvent.click(screen.getByRole('button', { name: t.session.check }))

    expect(await screen.findByRole('button', { name: t.session.next })).toHaveFocus()
  })

  describe('repeating mistakes', () => {
    async function recordMistakes(results: Record<string, CheckResponse>) {
      await finishSession({
        key: 'lesson:dopelniacz',
        lesson: 'dopelniacz',
        exercises: session.exercises,
        results: Object.fromEntries(Object.entries(results).map(([id, check]) => [id, { answers: ['x'], check, at: '2026-11-20' }])),
        startedAt: '2026-11-20',
      })
    }

    const renderRepeat = () =>
      renderRoutes([{ path: '/exercises/repeat', element: <SessionPage /> }], '/exercises/repeat?ids=e1,e2')

    it('leaves out mistakes that were answered correctly since', async () => {
      const fetchMock = stubServer()
      await recordMistakes({ e1: wrong, e2: wrong })
      await recordMistakes({ e2: right })

      renderRepeat()
      await screen.findByRole('heading', { level: 1 })

      const started = fetchMock.mock.calls.map(([url]) => String(url)).find((url) => url.startsWith('/api/exercises/session'))
      expect(started).toBe('/api/exercises/session?ids=e1')
    })

    it('says there is nothing to repeat when every mistake is resolved', async () => {
      const fetchMock = stubServer()
      await recordMistakes({ e1: wrong })
      await recordMistakes({ e1: { ...right, answers: [{ ...right.answers[0], given: 'sklepu', expected: 'sklepu' }] } })

      renderRepeat()

      expect(await screen.findByRole('heading', { level: 1, name: t.session.nothingToRepeatTitle })).toBeInTheDocument()
      expect(fetchMock.mock.calls.some(([url]) => String(url).startsWith('/api/exercises/session'))).toBe(false)
    })
  })
})
