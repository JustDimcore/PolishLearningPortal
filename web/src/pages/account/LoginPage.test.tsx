import { screen } from '@testing-library/react'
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
}

function renderLogin(path: string) {
  return renderRoutes(
    [
      { path: 'login', element: <LoginPage /> },
      { path: 'account', element: <PlaceholderPage title="account-page" note="" /> },
    ],
    path,
  )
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

  it('sends a signed-in visitor to the account', async () => {
    stubApi({ '/api/account': { ...anonymous, signedIn: true, name: 'Anna', provider: 'google' } })

    renderLogin('/login')

    expect(await screen.findByRole('heading', { level: 1, name: 'account-page' })).toBeInTheDocument()
  })
})
