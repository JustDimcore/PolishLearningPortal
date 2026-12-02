import { useState, type FormEvent } from 'react'
import { Link, Navigate, useLocation, useSearchParams } from 'react-router'
import { canSignIn } from '../../features/account/canSignIn.ts'
import { loginMaxLength, passwordMaxLength } from '../../features/account/credentials.ts'
import { PasswordField, TextField } from '../../features/account/fields.tsx'
import { returnPath } from '../../features/account/returnPath.ts'
import { useEnter } from '../../features/account/useEnter.ts'
import { format, t } from '../../i18n/index.ts'
import { useGetAccount, useSignIn } from '../../shared/api/generated/account/account.ts'

/** Sign-in: a login and password here, or a provider's site (the server redirects there and back to where the user was). */
export function LoginPage() {
  const account = useGetAccount()
  const location = useLocation()
  const [search] = useSearchParams()
  const enter = useEnter()
  const signIn = useSignIn({ mutation: { onSuccess: enter } })
  const [empty, setEmpty] = useState(false)
  const failed = search.has('error')

  // Not while signing in: the page leaves for where the visitor came from.
  if (account.data?.signedIn && signIn.isIdle) return <Navigate to="/account" replace />

  const target = returnPath(location.state)
  const providers = account.data?.providers ?? []
  const passwords = account.data?.passwords ?? false

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const login = String(form.get('login') ?? '').trim()
    const password = String(form.get('password') ?? '')
    const missing = !login || !password
    setEmpty(missing)
    signIn.reset()
    if (!missing) signIn.mutate({ data: { login, password } })
  }

  const signInError = empty
    ? t.account.credentialsEmpty
    : signIn.error?.status === 401
      ? t.account.credentialsWrong
      : signIn.error?.status === 429
        ? t.account.tooManyAttempts
        : signIn.isError
          ? t.account.signInError
          : null

  return (
    <main className="mx-auto max-w-[880px] px-4 pt-10 pb-18 md:px-10">
      <div className="kicker">{t.account.loginKicker}</div>
      <h1 className="mt-2 mb-0 font-display text-4xl leading-tight font-black tracking-tight uppercase">{t.account.loginTitle}</h1>
      <p className="mt-3 mb-0 max-w-[600px] text-[17px] leading-relaxed text-muted">{t.account.loginNote}</p>

      {failed && (
        <p role="alert" className="mt-8 mb-0 text-vermilion-dark">
          {t.account.loginError}
        </p>
      )}

      {account.isPending && <p className="mt-10 text-muted">{t.account.loading}</p>}
      {account.isError && (
        <p role="alert" className="mt-10 text-vermilion-dark">
          {t.account.loadError}
        </p>
      )}
      {account.data && !canSignIn(account.data) && <p className="mt-10 text-muted">{t.account.loginUnavailable}</p>}

      {passwords && (
        <>
          <form noValidate onSubmit={submit} className="mt-10 flex max-w-[420px] flex-col gap-7">
            <TextField name="login" label={t.account.loginLabel} autoComplete="username" maxLength={loginMaxLength} required />
            <PasswordField name="password" autoComplete="current-password" maxLength={passwordMaxLength} required />
            <div>
              <button type="submit" disabled={signIn.isPending} className="btn-pen font-bold">
                {t.account.signIn}
              </button>
              {signInError && (
                <p role="alert" className="mt-4 mb-0 text-vermilion-dark">
                  {signInError}
                </p>
              )}
            </div>
          </form>
          <p className="mt-8 mb-0 text-[15px] text-muted">
            {t.account.noAccount}{' '}
            <Link to="/register" state={location.state} className="underline">
              {t.account.noAccountLink}
            </Link>
          </p>
          <p className="mt-2 mb-0 text-[15px] text-muted">
            <Link to="/recover" state={location.state} className="underline">
              {t.account.forgotPassword}
            </Link>
          </p>
        </>
      )}

      {providers.length > 0 && (
        <div className="mt-10 flex flex-wrap items-center gap-x-5 gap-y-4">
          {providers.map((provider) => (
            // A plain link, not a router link: the server answers with a redirect to the provider.
            <a
              key={provider.id}
              href={`/api/account/login/${provider.id}?returnUrl=${encodeURIComponent(target)}`}
              className={passwords ? 'btn-pen' : 'btn-pen font-bold'}
            >
              {format(t.account.signInWith, { provider: provider.name })}
            </a>
          ))}
        </div>
      )}

      <p className="mt-8 mb-0 text-[15px] text-muted">
        <span aria-hidden="true" className="font-sans">↳ </span>
        {t.account.privacyPrompt} <Link to="/privacy">{t.account.privacyPromptLink}</Link>.
      </p>
    </main>
  )
}
