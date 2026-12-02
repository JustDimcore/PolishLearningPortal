import { fireEvent, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { format, t } from '../../i18n/index.ts'
import type { AccountStatus } from '../../shared/api/generated/model'
import { renderRoutes, stubApi } from '../../test/render.tsx'
import { PlaceholderPage } from '../PlaceholderPage.tsx'
import { LoginPage } from './LoginPage.tsx'

const anonymous: AccountStatus = {
  signedIn: false,
  name: null,
  provider: null,
  providers: [
    { id: 'google', name: 'Google' },
    { id: 'microsoft', name: 'Microsoft' },
  ],
  passwords: true,
}

function renderLogin(path: string) {
  return renderRoutes(
    [
      { path: 'login', element: <LoginPage /> },
      { path: 'account', element: <PlaceholderPage title="account-page" note="" /> },
      { path: 'lessons', element: <PlaceholderPage title="lessons-page" note="" /> },
    ],
    path,
  )
}

/** Answers GET with the status and POST with the given code; records the posted bodies. */
function stubSignIn(code: number) {
  const posted: unknown[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn((_url: string, init?: RequestInit) => {
      if ((init?.method ?? 'GET') === 'GET') return Promise.resolve(new Response(JSON.stringify(anonymous)))
      posted.push(JSON.parse(String(init?.body)))
      return Promise.resolve(new Response(null, { status: code }))
    }),
  )
  return posted
}

async function submit(login: string, password: string) {
  fireEvent.change(await screen.findByLabelText(t.account.loginLabel), { target: { value: login } })
  fireEvent.change(screen.getByLabelText(t.account.passwordLabel), { target: { value: password } })
  fireEvent.click(screen.getByRole('button', { name: t.account.signIn }))
}

describe('LoginPage', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('links to each provider, returning to the lessons by default', async () => {
    stubApi({ '/api/account': anonymous })

    renderLogin('/login')

    const google = await screen.findByRole('link', { name: format(t.account.signInWith, { provider: 'Google' }) })
    expect(google).toHaveAttribute('href', '/api/account/login/google?returnUrl=%2Flessons')
    expect(screen.getByRole('link', { name: format(t.account.signInWith, { provider: 'Microsoft' }) })).toBeInTheDocument()
  })

  it('reports a failed sign-in', async () => {
    stubApi({ '/api/account': anonymous })

    renderLogin('/login?error=1')

    expect(await screen.findByRole('alert')).toHaveTextContent(t.account.loginError)
  })

  it('signs in with a login and password', async () => {
    const posted = stubSignIn(204)
    renderLogin('/login')

    await submit(' anna ', 'correct horse')

    expect(await screen.findByRole('heading', { level: 1, name: 'lessons-page' })).toBeInTheDocument()
    expect(posted).toEqual([{ login: 'anna', password: 'correct horse' }])
  })

  it.each([
    [401, t.account.credentialsWrong],
    [429, t.account.tooManyAttempts],
    [500, t.account.signInError],
  ])('reports a refused sign-in (%i)', async (code, message) => {
    stubSignIn(code)
    renderLogin('/login')

    await submit('anna', 'wrong password')

    expect(await screen.findByRole('alert')).toHaveTextContent(message)
  })

  it('does not send empty fields', async () => {
    const posted = stubSignIn(204)
    renderLogin('/login')

    await submit('anna', '')

    expect(screen.getByRole('alert')).toHaveTextContent(t.account.credentialsEmpty)
    expect(posted).toEqual([])
  })

  it('links to the registration', async () => {
    stubApi({ '/api/account': anonymous })

    renderLogin('/login')

    expect(await screen.findByRole('link', { name: t.account.noAccountLink })).toHaveAttribute('href', '/register')
    expect(screen.getByRole('link', { name: t.account.forgotPassword })).toHaveAttribute('href', '/recover')
  })

  it('shows no password form when passwords are off', async () => {
    stubApi({ '/api/account': { ...anonymous, passwords: false } })

    renderLogin('/login')

    await screen.findByRole('link', { name: format(t.account.signInWith, { provider: 'Google' }) })
    expect(screen.queryByLabelText(t.account.passwordLabel)).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: t.account.noAccountLink })).not.toBeInTheDocument()
  })

  it('sends a signed-in visitor to the account', async () => {
    stubApi({ '/api/account': { ...anonymous, signedIn: true, name: 'Anna', provider: 'google' } })

    renderLogin('/login')

    expect(await screen.findByRole('heading', { level: 1, name: 'account-page' })).toBeInTheDocument()
  })
})
