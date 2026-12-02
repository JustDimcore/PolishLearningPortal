import { fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from '../../i18n/index.ts'
import { renderRoutes } from '../../test/render.tsx'
import { ChangePassword, NewRecoveryCode } from './PasswordSettings.tsx'

const newCode = 'AAAA-BBBB-CCCC-DDDD-EEEE'

/** Answers every request with the given code; records the posted bodies by URL. */
function stubPost(code: number, body: unknown = null) {
  const posted: [string, unknown][] = []
  vi.stubGlobal(
    'fetch',
    vi.fn((url: string, init?: RequestInit) => {
      posted.push([url, JSON.parse(String(init?.body))])
      return Promise.resolve(new Response(body ? JSON.stringify(body) : null, { status: code }))
    }),
  )
  return posted
}

const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))

describe('ChangePassword', () => {
  afterEach(() => vi.unstubAllGlobals())

  function change(current: string, next: string) {
    renderRoutes([{ path: 'account', element: <ChangePassword /> }], '/account')
    click(t.account.changePasswordToggle)
    type(t.account.currentPasswordLabel, current)
    type(t.account.newPasswordLabel, next)
    click(t.account.changePasswordSubmit)
  }

  it('changes the password and says so', async () => {
    const posted = stubPost(204)

    change('correct horse', 'battery staple')

    expect(await screen.findByText(t.account.passwordChanged)).toHaveAttribute('role', 'status')
    expect(posted).toEqual([['/api/account/password', { currentPassword: 'correct horse', newPassword: 'battery staple' }]])
    expect(screen.queryByLabelText(t.account.newPasswordLabel)).not.toBeInTheDocument()
  })

  it.each([
    [403, t.account.currentPasswordLabel, t.account.passwordWrong],
    [400, t.account.newPasswordLabel, t.account.passwordIsLogin],
  ])('points at the refused field (%i)', async (code, label, message) => {
    stubPost(code)

    change('correct horse', 'battery staple')

    await waitFor(() => expect(screen.getByLabelText(label)).toHaveAccessibleDescription(message))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it.each([
    [429, t.account.tooManyAttempts],
    [500, t.account.changePasswordError],
  ])('reports a failure (%i)', async (code, message) => {
    stubPost(code)

    change('correct horse', 'battery staple')

    expect(await screen.findByRole('alert')).toHaveTextContent(message)
  })

  it('does not send a short password', () => {
    const posted = stubPost(204)

    change('correct horse', 'short')

    expect(screen.getByLabelText(t.account.newPasswordLabel)).toBeInvalid()
    expect(posted).toEqual([])
  })
})

describe('NewRecoveryCode', () => {
  afterEach(() => vi.unstubAllGlobals())

  function renew(password: string) {
    renderRoutes([{ path: 'account', element: <NewRecoveryCode /> }], '/account')
    click(t.account.newCodeToggle)
    type(t.account.currentPasswordLabel, password)
    click(t.account.newCodeSubmit)
  }

  it('shows the new code and copies it', async () => {
    const posted = stubPost(200, { recoveryCode: newCode })
    const writeText = vi.fn().mockResolvedValue(undefined)
    vi.stubGlobal('navigator', { ...navigator, clipboard: { writeText } })

    renew('correct horse')

    expect(await screen.findByText(newCode)).toBeInTheDocument()
    expect(posted).toEqual([['/api/account/recovery-code', { password: 'correct horse' }]])
    click(t.account.codeCopy)
    expect(await screen.findByText(t.account.codeCopied)).toBeInTheDocument()
    expect(writeText).toHaveBeenCalledWith(newCode)
  })

  it('points at a wrong password', async () => {
    stubPost(403)

    renew('wrong password')

    await waitFor(() => expect(screen.getByLabelText(t.account.currentPasswordLabel)).toHaveAccessibleDescription(t.account.passwordWrong))
  })
})
