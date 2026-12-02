import { fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { format, t } from '../../i18n/index.ts'
import type { AccountStatus } from '../../shared/api/generated/model'
import { renderRoutes } from '../../test/render.tsx'
import { PlaceholderPage } from '../PlaceholderPage.tsx'
import { AccountPage } from './AccountPage.tsx'

const signedIn: AccountStatus = {
  signedIn: true,
  name: 'Anna',
  provider: 'google',
  providers: [{ id: 'google', name: 'Google' }],
  passwords: true,
}

/** Answers GET /api/account with the status; records the other calls and answers them 204. */
function stubAccount(status: AccountStatus) {
  const calls: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn((url: string, init?: RequestInit) => {
      const method = init?.method ?? 'GET'
      if (method === 'GET' && url === '/api/account') return Promise.resolve(new Response(JSON.stringify(status)))
      calls.push(`${method} ${url}`)
      return Promise.resolve(new Response(null, { status: 204 }))
    }),
  )
  return calls
}

function renderAccount() {
  return renderRoutes(
    [
      { path: 'account', element: <AccountPage /> },
      { path: 'lessons', element: <PlaceholderPage title="lessons-page" note="" /> },
      { path: 'login', element: <PlaceholderPage title="login-page" note="" /> },
    ],
    '/account',
  )
}

describe('AccountPage', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows who is signed in', async () => {
    stubAccount(signedIn)

    renderAccount()

    expect(await screen.findByText('Anna')).toBeInTheDocument()
    expect(screen.getByText(format(t.account.viaProvider, { provider: 'Google' }))).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t.account.changePasswordToggle })).not.toBeInTheDocument()
  })

  it('names the login and password as the way to sign in', async () => {
    stubAccount({ ...signedIn, provider: 'password' })

    renderAccount()

    expect(await screen.findByText(format(t.account.viaProvider, { provider: t.account.passwordProvider }))).toBeInTheDocument()
    expect(screen.getByRole('button', { name: t.account.changePasswordToggle })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: t.account.newCodeToggle })).toBeInTheDocument()
  })

  it('sends an anonymous visitor to the login page', async () => {
    stubAccount({ ...signedIn, signedIn: false, name: null, provider: null })

    renderAccount()

    expect(await screen.findByRole('heading', { level: 1, name: 'login-page' })).toBeInTheDocument()
  })

  it('signs out and goes to the lessons', async () => {
    const calls = stubAccount(signedIn)
    renderAccount()

    fireEvent.click(await screen.findByRole('button', { name: t.account.signOut }))

    expect(await screen.findByRole('heading', { level: 1, name: 'lessons-page' })).toBeInTheDocument()
    expect(calls).toEqual(['POST /api/account/logout'])
  })

  it('deletes the account only after the confirmation', async () => {
    const calls = stubAccount(signedIn)
    renderAccount()

    fireEvent.click(await screen.findByRole('button', { name: t.account.deleteToggle }))
    expect(screen.getByText(t.account.deleteWarning)).toBeInTheDocument()
    expect(calls).toEqual([])

    fireEvent.click(screen.getByRole('button', { name: t.account.deleteConfirm }))

    await waitFor(() => expect(calls).toEqual(['DELETE /api/account']))
    expect(await screen.findByRole('heading', { level: 1, name: 'lessons-page' })).toBeInTheDocument()
  })

  it('does not delete when the confirmation is cancelled', async () => {
    const calls = stubAccount(signedIn)
    renderAccount()

    fireEvent.click(await screen.findByRole('button', { name: t.account.deleteToggle }))
    fireEvent.click(screen.getByRole('button', { name: t.account.deleteCancel }))

    expect(screen.queryByText(t.account.deleteWarning)).not.toBeInTheDocument()
    expect(calls).toEqual([])
  })
})
