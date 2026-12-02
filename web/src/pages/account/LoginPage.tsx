import { Link, Navigate, useLocation, useSearchParams } from 'react-router'
import { format, t } from '../../i18n/index.ts'
import { useGetAccount } from '../../shared/api/generated/account/account.ts'
import { returnPath } from '../../features/account/returnPath.ts'

/** Sign-in: one link per configured provider; the server redirects to the provider and back to where the user was. */
export function LoginPage() {
  const account = useGetAccount()
  const location = useLocation()
  const [search] = useSearchParams()
  const failed = search.has('error')

  if (account.data?.signedIn) return <Navigate to="/account" replace />

  const target = returnPath(location.state)
  const providers = account.data?.providers ?? []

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
      {account.data && providers.length === 0 && <p className="mt-10 text-muted">{t.account.loginUnavailable}</p>}

      {providers.length > 0 && (
        <div className="mt-10 flex flex-wrap items-center gap-x-5 gap-y-4">
          {providers.map((provider) => (
            // A plain link, not a router link: the server answers with a redirect to the provider.
            <a
              key={provider.id}
              href={`/api/account/login/${provider.id}?returnUrl=${encodeURIComponent(target)}`}
              className="btn-pen font-bold"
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
