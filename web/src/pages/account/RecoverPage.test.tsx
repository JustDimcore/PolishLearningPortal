import { fireEvent, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from '../../i18n/index.ts'
import type { AccountStatus } from '../../shared/api/generated/model'
import { renderRoutes } from '../../test/render.tsx'
import { PlaceholderPage } from '../PlaceholderPage.tsx'
import { RecoverPage } from './RecoverPage.tsx'

const anonymous: AccountStatus = { signedIn: false, name: null, provider: null, providers: [], passwords: true }
const newCode = 'AAAA-BBBB-CCCC-DDDD-EEEE'

function stubRecover(code: number, status: AccountStatus = anonymous) {
  const posted: unknown[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn((_url: string, init?: RequestInit) => {
      if ((init?.method ?? 'GET') === 'GET') return Promise.resolve(new Response(JSON.stringify(status)))
      posted.push(JSON.parse(String(init?.body)))
      return Promise.resolve(new Response(code === 200 ? JSON.stringify({ recoveryCode: newCode }) : null, { status: code }))
    }),
  )
  return posted
}

function renderRecover() {
  return renderRoutes(
    [
      { path: 'recover', element: <RecoverPage /> },
      { path: 'lessons', element: <PlaceholderPage title="lessons-page" note="" /> },
      { path: 'login', element: <PlaceholderPage title="login-page" note="" /> },
      { path: 'account', element: <PlaceholderPage title="account-page" note="" /> },
    ],
    '/recover',
  )
}

async function submit(login: string, code: string, password: string) {
  fireEvent.change(await screen.findByLabelText(t.account.loginLabel), { target: { value: login } })
  fireEvent.change(screen.getByLabelText(t.account.codeLabel), { target: { value: code } })
  fireEvent.change(screen.getByLabelText(t.account.newPasswordLabel), { target: { value: password } })
  fireEvent.click(screen.getByRole('button', { name: t.account.recoverSubmit }))
}

describe('RecoverPage', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('sets a new password, shows the next code and goes on', async () => {
    const posted = stubRecover(200)
    renderRecover()

    await submit(' anna ', ' 1111-2222 ', 'battery staple')

    expect(await screen.findByText(newCode)).toBeInTheDocument()
    expect(posted).toEqual([{ login: 'anna', code: '1111-2222', newPassword: 'battery staple' }])
    fireEvent.click(screen.getByRole('button', { name: t.account.codeContinue }))
    expect(await screen.findByRole('heading', { level: 1, name: 'lessons-page' })).toBeInTheDocument()
  })

  it.each([
    [401, t.account.recoverWrong],
    [429, t.account.tooManyAttempts],
    [500, t.account.recoverError],
  ])('reports a refused recovery (%i)', async (code, message) => {
    stubRecover(code)
    renderRecover()

    await submit('anna', '1111-2222', 'battery staple')

    expect(await screen.findByRole('alert')).toHaveTextContent(message)
  })

  it('does not send an incomplete form or a bad password', async () => {
    const posted = stubRecover(200)
    renderRecover()

    await submit('anna', '', 'battery staple')
    expect(screen.getByRole('alert')).toHaveTextContent(t.account.recoverEmpty)

    await submit('anna', '1111-2222', 'short')
    expect(screen.getByLabelText(t.account.newPasswordLabel)).toBeInvalid()
    expect(posted).toEqual([])
  })

  it('is not available when passwords are off', async () => {
    stubRecover(200, { ...anonymous, passwords: false })
    renderRecover()

    expect(await screen.findByRole('heading', { level: 1, name: 'login-page' })).toBeInTheDocument()
  })
})
