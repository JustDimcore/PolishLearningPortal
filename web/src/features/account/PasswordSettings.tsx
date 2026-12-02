import { useRef, useState, type FormEvent } from 'react'
import { t } from '../../i18n/index.ts'
import { useChangePassword, useNewRecoveryCode } from '../../shared/api/generated/account/account.ts'
import { passwordMaxLength, passwordMinLength } from './credentials.ts'
import { PasswordField } from './fields.tsx'
import { RecoveryCode } from './RecoveryCode.tsx'

const field = (form: HTMLFormElement, name: string) => String(new FormData(form).get(name) ?? '')

const formClass = 'flex max-w-[420px] flex-col gap-7'
const actionsClass = 'flex flex-wrap items-center gap-x-6 gap-y-3'

/** What to say about a refused request; a wrong password is shown at its field instead. */
function refusal(status: number, otherwise: string): string | null {
  if (status === 403) return null
  return status === 429 ? t.account.tooManyAttempts : otherwise
}

/** Password change, opened by a button. */
export function ChangePassword() {
  const [open, setOpen] = useState(false)
  const [newError, setNewError] = useState<string>()
  const currentInput = useRef<HTMLInputElement>(null)
  const newInput = useRef<HTMLInputElement>(null)
  const change = useChangePassword({
    mutation: {
      onSuccess: () => setOpen(false),
      onError: (error) => {
        if (error.status === 403) currentInput.current?.focus()
        // The client cannot compare with the login here, so the server's refusal means exactly that.
        if (error.status === 400) {
          setNewError(t.account.passwordIsLogin)
          newInput.current?.focus()
        }
      },
    },
  })

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const currentPassword = field(event.currentTarget, 'currentPassword')
    const newPassword = field(event.currentTarget, 'newPassword')
    const problem = newPassword.length < passwordMinLength || newPassword.length > passwordMaxLength ? t.account.passwordRule : undefined
    setNewError(problem)
    change.reset()
    if (!currentPassword) currentInput.current?.focus()
    else if (problem) newInput.current?.focus()
    else change.mutate({ data: { currentPassword, newPassword } })
  }

  const failure = change.error && change.error.status !== 400 ? refusal(change.error.status, t.account.changePasswordError) : null

  return (
    <section aria-labelledby="account-password">
      <h2 id="account-password" className="kicker mt-0 mb-3">
        {t.account.passwordLabel}
      </h2>
      {!open ? (
        <>
          <button
            type="button"
            aria-expanded={false}
            onClick={() => {
              change.reset()
              setNewError(undefined)
              setOpen(true)
            }}
            className="btn-quiet"
          >
            {t.account.changePasswordToggle}
          </button>
          <p role="status" className="mt-3 mb-0 text-[15px] empty:hidden">
            {change.isSuccess && t.account.passwordChanged}
          </p>
        </>
      ) : (
        <form noValidate onSubmit={submit} className={formClass}>
          <PasswordField
            ref={currentInput}
            name="currentPassword"
            label={t.account.currentPasswordLabel}
            error={change.error?.status === 403 ? t.account.passwordWrong : undefined}
            autoComplete="current-password"
            maxLength={passwordMaxLength}
            required
          />
          <PasswordField
            ref={newInput}
            name="newPassword"
            label={t.account.newPasswordLabel}
            hint={t.account.passwordRule}
            error={newError}
            autoComplete="new-password"
            maxLength={passwordMaxLength}
            required
          />
          <div className={actionsClass}>
            <button type="submit" disabled={change.isPending} className="btn-pen font-bold">
              {t.account.changePasswordSubmit}
            </button>
            <button type="button" onClick={() => setOpen(false)} className="btn-quiet">
              {t.account.deleteCancel}
            </button>
          </div>
          {failure && (
            <p role="alert" className="m-0 text-vermilion-dark">
              {failure}
            </p>
          )}
        </form>
      )}
    </section>
  )
}

/** A new recovery code instead of a lost one, opened by a button. */
export function NewRecoveryCode() {
  const [open, setOpen] = useState(false)
  const input = useRef<HTMLInputElement>(null)
  const renew = useNewRecoveryCode({
    mutation: {
      onError: (error) => {
        if (error.status === 403) input.current?.focus()
      },
    },
  })

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const password = field(event.currentTarget, 'password')
    renew.reset()
    if (password) renew.mutate({ data: { password } })
    else input.current?.focus()
  }

  const failure = renew.error ? refusal(renew.error.status, t.account.newCodeError) : null

  return (
    <section aria-labelledby="account-code">
      <h2 id="account-code" className="kicker mt-0 mb-3">
        {t.account.codeLabel}
      </h2>
      {renew.data ? (
        <RecoveryCode code={renew.data.recoveryCode} />
      ) : !open ? (
        <button type="button" aria-expanded={false} onClick={() => setOpen(true)} className="btn-quiet">
          {t.account.newCodeToggle}
        </button>
      ) : (
        <form noValidate onSubmit={submit} className={formClass}>
          <p className="m-0 text-[17px] leading-relaxed">{t.account.newCodeNote}</p>
          <PasswordField
            ref={input}
            name="password"
            label={t.account.currentPasswordLabel}
            error={renew.error?.status === 403 ? t.account.passwordWrong : undefined}
            autoComplete="current-password"
            maxLength={passwordMaxLength}
            required
          />
          <div className={actionsClass}>
            <button type="submit" disabled={renew.isPending} className="btn-pen font-bold">
              {t.account.newCodeSubmit}
            </button>
            <button
              type="button"
              onClick={() => {
                renew.reset()
                setOpen(false)
              }}
              className="btn-quiet"
            >
              {t.account.deleteCancel}
            </button>
          </div>
          {failure && (
            <p role="alert" className="m-0 text-vermilion-dark">
              {failure}
            </p>
          )}
        </form>
      )}
    </section>
  )
}
