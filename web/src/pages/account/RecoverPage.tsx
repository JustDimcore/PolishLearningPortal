import { useQueryClient } from '@tanstack/react-query'
import { useRef, useState, type FormEvent } from 'react'
import { Link, Navigate, useLocation } from 'react-router'
import { loginMaxLength, newPasswordError, passwordMaxLength } from '../../features/account/credentials.ts'
import { PasswordField, TextField } from '../../features/account/fields.tsx'
import { t } from '../../i18n/index.ts'
import { getGetAccountQueryKey, useGetAccount, useRecover } from '../../shared/api/generated/account/account.ts'
import { RecoveryCodePage } from './RecoveryCodePage.tsx'

/** A forgotten password: the recovery code sets a new one and signs in. */
export function RecoverPage() {
  const account = useGetAccount()
  const queryClient = useQueryClient()
  const location = useLocation()
  const [missing, setMissing] = useState(false)
  const [passwordError, setPasswordError] = useState<string>()
  const passwordInput = useRef<HTMLInputElement>(null)
  const recover = useRecover({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetAccountQueryKey() }) },
  })

  if (recover.data) return <RecoveryCodePage code={recover.data.recoveryCode} />
  if (account.data?.signedIn && recover.isIdle) return <Navigate to="/account" replace />
  if (account.data && !account.data.passwords) return <Navigate to="/login" state={location.state} replace />

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const text = (field: string) => String(form.get(field) ?? '')
    const data = { login: text('login').trim(), code: text('code').trim(), newPassword: text('newPassword') }
    const incomplete = !data.login || !data.code
    const problem = newPasswordError(data.login, data.newPassword)
    setMissing(incomplete)
    setPasswordError(problem)
    recover.reset()
    if (incomplete) return
    if (problem) passwordInput.current?.focus()
    else recover.mutate({ data })
  }

  const error = missing
    ? t.account.recoverEmpty
    : recover.error?.status === 401
      ? t.account.recoverWrong
      : recover.error?.status === 429
        ? t.account.tooManyAttempts
        : recover.isError
          ? t.account.recoverError
          : null

  return (
    <main className="mx-auto max-w-[880px] px-4 pt-10 pb-18 md:px-10">
      <div className="kicker">{t.account.loginKicker}</div>
      <h1 className="mt-2 mb-0 font-display text-4xl leading-tight font-black tracking-tight uppercase">{t.account.recoverTitle}</h1>
      <p className="mt-3 mb-0 max-w-[600px] text-[17px] leading-relaxed text-muted">{t.account.recoverNote}</p>

      <form noValidate onSubmit={submit} className="mt-10 flex max-w-[420px] flex-col gap-7">
        <TextField name="login" label={t.account.loginLabel} autoComplete="username" maxLength={loginMaxLength} required />
        <TextField name="code" label={t.account.codeLabel} autoComplete="off" maxLength={100} required />
        <PasswordField
          ref={passwordInput}
          name="newPassword"
          label={t.account.newPasswordLabel}
          hint={t.account.passwordRule}
          error={passwordError}
          autoComplete="new-password"
          maxLength={passwordMaxLength}
          required
        />
        <div>
          <button type="submit" disabled={recover.isPending} className="btn-pen font-bold">
            {t.account.recoverSubmit}
          </button>
          {error && (
            <p role="alert" className="mt-4 mb-0 text-vermilion-dark">
              {error}
            </p>
          )}
        </div>
      </form>

      <p className="mt-10 mb-0 text-[15px] text-muted">
        <Link to="/login" state={location.state} className="underline">
          {t.account.backToLogin}
        </Link>
      </p>
    </main>
  )
}
