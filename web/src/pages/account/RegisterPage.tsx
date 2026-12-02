import { useQueryClient } from '@tanstack/react-query'
import { useRef, useState, type FormEvent } from 'react'
import { Link, Navigate, useLocation } from 'react-router'
import { loginMaxLength, nameMaxLength, passwordMaxLength, registrationErrors, type RegistrationErrors } from '../../features/account/credentials.ts'
import { PasswordField, TextField } from '../../features/account/fields.tsx'
import { t } from '../../i18n/index.ts'
import { getGetAccountQueryKey, useGetAccount, useRegister } from '../../shared/api/generated/account/account.ts'
import { RecoveryCodePage } from './RecoveryCodePage.tsx'

/** A new account with a login and a password; registering also signs in and gives the recovery code. */
export function RegisterPage() {
  const account = useGetAccount()
  const location = useLocation()
  const queryClient = useQueryClient()
  const [errors, setErrors] = useState<RegistrationErrors>({})
  const loginInput = useRef<HTMLInputElement>(null)
  const passwordInput = useRef<HTMLInputElement>(null)
  const nameInput = useRef<HTMLInputElement>(null)

  const register = useRegister({
    mutation: {
      onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetAccountQueryKey() }),
      onError: (error) => {
        if (error.status !== 409) return
        setErrors({ login: t.account.loginTaken })
        loginInput.current?.focus()
      },
    },
  })

  if (register.data) return <RecoveryCodePage code={register.data.recoveryCode} />
  // Not while registering: the new account is already signed in, and its code has to be shown first.
  if (account.data?.signedIn && register.isIdle) return <Navigate to="/account" replace />
  if (account.data && !account.data.passwords) return <Navigate to="/login" state={location.state} replace />

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const text = (field: string) => String(form.get(field) ?? '')
    const data = { login: text('login').trim(), password: text('password'), name: text('name').trim() }
    const found = registrationErrors(data)
    setErrors(found)
    register.reset()
    if (found.login) loginInput.current?.focus()
    else if (found.password) passwordInput.current?.focus()
    else if (found.name) nameInput.current?.focus()
    else register.mutate({ data: { ...data, name: data.name || null } })
  }

  return (
    <main className="mx-auto max-w-[880px] px-4 pt-10 pb-18 md:px-10">
      <div className="kicker">{t.account.loginKicker}</div>
      <h1 className="mt-2 mb-0 font-display text-4xl leading-tight font-black tracking-tight uppercase">{t.account.registerTitle}</h1>

      <form noValidate onSubmit={submit} className="mt-10 flex max-w-[420px] flex-col gap-7">
        <TextField
          ref={loginInput}
          name="login"
          label={t.account.loginLabel}
          hint={t.account.loginRule}
          error={errors.login}
          autoComplete="username"
          maxLength={loginMaxLength}
          required
        />
        <PasswordField
          ref={passwordInput}
          name="password"
          hint={t.account.passwordRule}
          error={errors.password}
          autoComplete="new-password"
          maxLength={passwordMaxLength}
          required
        />
        <TextField
          ref={nameInput}
          name="name"
          label={t.account.nameLabel}
          hint={t.account.nameHint}
          error={errors.name}
          autoComplete="nickname"
          maxLength={nameMaxLength}
        />
        <p className="m-0 text-[15px]">
          <span aria-hidden="true" className="font-sans">↳ </span>
          {t.account.noRecovery}
        </p>
        <div>
          <button type="submit" disabled={register.isPending} className="btn-pen font-bold">
            {t.account.registerSubmit}
          </button>
          {register.isError && register.error.status !== 409 && (
            <p role="alert" className="mt-4 mb-0 text-vermilion-dark">
              {register.error.status === 429 ? t.account.tooManyAttempts : t.account.registerError}
            </p>
          )}
        </div>
      </form>

      <p className="mt-10 mb-0 text-[15px] text-muted">
        {t.account.haveAccount}{' '}
        <Link to="/login" state={location.state} className="underline">
          {t.account.haveAccountLink}
        </Link>
      </p>
      <p className="mt-3 mb-0 text-[15px] text-muted">
        <span aria-hidden="true" className="font-sans">↳ </span>
        {t.account.privacyPrompt} <Link to="/privacy">{t.account.privacyPromptLink}</Link>.
      </p>
    </main>
  )
}
