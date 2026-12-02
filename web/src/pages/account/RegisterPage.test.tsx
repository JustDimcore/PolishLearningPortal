import { fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from '../../i18n/index.ts'
import type { AccountStatus } from '../../shared/api/generated/model'
import { renderRoutes } from '../../test/render.tsx'
import { PlaceholderPage } from '../PlaceholderPage.tsx'
import { RegisterPage } from './RegisterPage.tsx'

const anonymous: AccountStatus = { signedIn: false, name: null, provider: null, providers: [], passwords: true }

const recoveryCode = 'AAAA-BBBB-CCCC-DDDD-EEEE'

/** Answers GET /api/account with the status and any POST with the given code; records the posted bodies. */
function stubRegister(code: number, status: AccountStatus = anonymous) {
  const posted: unknown[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn((_url: string, init?: RequestInit) => {
      if ((init?.method ?? 'GET') === 'GET') return Promise.resolve(new Response(JSON.stringify(status)))
      posted.push(JSON.parse(String(init?.body)))
      return Promise.resolve(new Response(code === 200 ? JSON.stringify({ recoveryCode }) : null, { status: code }))
    }),
  )
  return posted
}

function renderRegister() {
  return renderRoutes(
    [
      { path: 'register', element: <RegisterPage /> },
      { path: 'lessons', element: <PlaceholderPage title="lessons-page" note="" /> },
      { path: 'login', element: <PlaceholderPage title="login-page" note="" /> },
      { path: 'account', element: <PlaceholderPage title="account-page" note="" /> },
    ],
    '/register',
  )
}

async function submit(login: string, password: string, name = '') {
  fireEvent.change(await screen.findByLabelText(t.account.loginLabel), { target: { value: login } })
  fireEvent.change(screen.getByLabelText(t.account.passwordLabel), { target: { value: password } })
  fireEvent.change(screen.getByLabelText(t.account.nameLabel), { target: { value: name } })
  fireEvent.click(screen.getByRole('button', { name: t.account.registerSubmit }))
}

describe('RegisterPage', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('registers, shows the recovery code and goes to the lessons', async () => {
    const posted = stubRegister(200)
    renderRegister()

    await submit(' anna ', 'correct horse', ' Anna ')

    expect(await screen.findByText(recoveryCode)).toBeInTheDocument()
    expect(screen.getByRole('heading', { level: 1, name: t.account.codeTitle })).toHaveFocus()
    fireEvent.click(screen.getByRole('button', { name: t.account.codeContinue }))
    expect(await screen.findByRole('heading', { level: 1, name: 'lessons-page' })).toBeInTheDocument()
    expect(posted).toEqual([{ login: 'anna', password: 'correct horse', name: 'Anna' }])
  })

  it('sends no name when it is empty', async () => {
    const posted = stubRegister(200)
    renderRegister()

    await submit('anna', 'correct horse')

    await waitFor(() => expect(posted).toEqual([{ login: 'anna', password: 'correct horse', name: null }]))
  })

  it.each([
    ['an email as a login', 'anna@example.com', 'correct horse', t.account.loginLabel, t.account.loginRule],
    ['a short password', 'anna', '1234567', t.account.passwordLabel, t.account.passwordRule],
    ['the login as a password', 'anna.kowalska', 'Anna.Kowalska', t.account.passwordLabel, t.account.passwordIsLogin],
  ])('does not send %s', async (_case, login, password, field, message) => {
    const posted = stubRegister(200)
    renderRegister()

    await submit(login, password)

    expect(screen.getByLabelText(field)).toHaveAccessibleDescription(message)
    expect(screen.getByLabelText(field)).toBeInvalid()
    expect(screen.getByLabelText(field)).toHaveFocus()
    expect(posted).toEqual([])
  })

  it('says that the login is taken', async () => {
    stubRegister(409)
    renderRegister()

    await submit('anna', 'correct horse')

    expect(await screen.findByText(t.account.loginTaken)).toBeInTheDocument()
    expect(screen.getByLabelText(t.account.loginLabel)).toBeInvalid()
  })

  it.each([
    [429, t.account.tooManyAttempts],
    [500, t.account.registerError],
  ])('reports a failure (%i)', async (code, message) => {
    stubRegister(code)
    renderRegister()

    await submit('anna', 'correct horse')

    expect(await screen.findByRole('alert')).toHaveTextContent(message)
  })

  it('shows the password on demand', async () => {
    stubRegister(200)
    renderRegister()

    expect(await screen.findByLabelText(t.account.passwordLabel)).toHaveAttribute('type', 'password')
    fireEvent.click(screen.getByRole('checkbox', { name: t.account.showPassword }))

    expect(screen.getByLabelText(t.account.passwordLabel)).toHaveAttribute('type', 'text')
  })

  it('is not available when passwords are off', async () => {
    stubRegister(200, { ...anonymous, passwords: false })
    renderRegister()

    expect(await screen.findByRole('heading', { level: 1, name: 'login-page' })).toBeInTheDocument()
  })

  it('sends a signed-in visitor to the account', async () => {
    stubRegister(200, { ...anonymous, signedIn: true, name: 'Anna', provider: 'password' })
    renderRegister()

    expect(await screen.findByRole('heading', { level: 1, name: 'account-page' })).toBeInTheDocument()
  })
})
