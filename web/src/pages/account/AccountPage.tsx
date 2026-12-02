import { useQueryClient } from '@tanstack/react-query'
import { useId, useState } from 'react'
import { Link, Navigate, useNavigate } from 'react-router'
import { ChangePassword, NewRecoveryCode } from '../../features/account/PasswordSettings.tsx'
import { format, t } from '../../i18n/index.ts'
import { getGetAccountQueryKey, useDeleteAccount, useGetAccount, useLogout } from '../../shared/api/generated/account/account.ts'

const primary = 'btn-pen font-bold'
const quiet = 'btn-quiet'

/** Who is signed in, sign-out, the password and its recovery code, and account deletion behind an inline confirmation. */
export function AccountPage() {
  const account = useGetAccount()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [confirming, setConfirming] = useState(false)
  const confirmId = useId()

  const leave = async () => {
    // Leave first: with the stale "signed in" answer gone, this page would redirect to the login page.
    await navigate('/lessons')
    await queryClient.invalidateQueries({ queryKey: getGetAccountQueryKey() })
  }
  const logout = useLogout({ mutation: { onSuccess: leave } })
  const remove = useDeleteAccount({ mutation: { onSuccess: leave } })

  if (account.data && !account.data.signedIn) return <Navigate to="/login" replace />

  const status = account.data
  const provider =
    status?.provider === 'password'
      ? t.account.passwordProvider
      : (status?.providers.find((p) => p.id === status.provider)?.name ?? status?.provider)

  return (
    <main className="mx-auto flex max-w-[880px] flex-col gap-14 px-4 pt-10 pb-18 md:px-10">
      <header>
        <div className="kicker">{t.account.accountKicker}</div>
        <h1 className="mt-2 mb-0 font-display text-4xl leading-tight font-black tracking-tight uppercase">{t.account.accountTitle}</h1>
      </header>

      {account.isPending && <p className="m-0 text-muted">{t.account.loading}</p>}
      {account.isError && (
        <p role="alert" className="m-0 text-vermilion-dark">
          {t.account.loadError}
        </p>
      )}

      {status?.signedIn && (
        <>
          <section aria-labelledby="account-who">
            <h2 id="account-who" className="kicker mt-0 mb-3">
              {t.account.signedInAs}
            </h2>
            <p className="m-0 font-display text-[22px] font-black">{status.name ?? t.account.accountFallback}</p>
            {provider && <p className="mt-1 mb-0 text-[15px] text-muted">{format(t.account.viaProvider, { provider })}</p>}
            <div className="mt-6 flex flex-wrap items-center gap-x-6 gap-y-3">
              <button type="button" onClick={() => logout.mutate()} disabled={logout.isPending} className={primary}>
                {t.account.signOut}
              </button>
            </div>
            {logout.isError && (
              <p role="alert" className="mt-4 mb-0 text-vermilion-dark">
                {t.account.signOutError}
              </p>
            )}
          </section>

          {status.provider === 'password' && status.passwords && (
            <>
              <ChangePassword />
              <NewRecoveryCode />
            </>
          )}

          <section aria-labelledby="account-delete">
            <h2 id="account-delete" className="kicker mt-0 mb-3">
              {t.account.deleteTitle}
            </h2>
            {!confirming ? (
              <button
                type="button"
                aria-expanded={false}
                aria-controls={confirmId}
                onClick={() => setConfirming(true)}
                className={quiet}
              >
                {t.account.deleteToggle}
              </button>
            ) : (
              <div id={confirmId}>
                <p className="m-0 max-w-[600px] text-[17px] leading-relaxed">{t.account.deleteWarning}</p>
                <div className="mt-5 flex flex-wrap items-center gap-x-6 gap-y-3">
                  <button type="button" onClick={() => remove.mutate()} disabled={remove.isPending} className={primary}>
                    {t.account.deleteConfirm}
                  </button>
                  <button type="button" onClick={() => setConfirming(false)} className={quiet}>
                    {t.account.deleteCancel}
                  </button>
                </div>
              </div>
            )}
            {remove.isError && (
              <p role="alert" className="mt-4 mb-0 text-vermilion-dark">
                {t.account.deleteError}
              </p>
            )}
          </section>
        </>
      )}

      <p className="m-0 text-[15px] text-muted">
        <span aria-hidden="true" className="font-sans">↳ </span>
        {t.account.privacyPrompt} <Link to="/privacy">{t.account.privacyPromptLink}</Link>.
      </p>
    </main>
  )
}
