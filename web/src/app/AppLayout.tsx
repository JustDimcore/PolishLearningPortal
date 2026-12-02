import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef } from 'react'
import { Link, NavLink, Outlet, ScrollRestoration, useLocation } from 'react-router'
import { canSignIn } from '../features/account/canSignIn.ts'
import { t } from '../i18n/index.ts'
import { useGetAccount } from '../shared/api/generated/account/account.ts'
import { useGetVersion } from '../shared/api/generated/app-info/app-info.ts'

const sections = [
  { to: '/lessons', label: t.nav.lessons },
  { to: '/exercises', label: t.nav.exercises },
  { to: '/cheatsheet', label: t.nav.cheatsheet },
  { to: '/mistakes', label: t.nav.mistakes },
]

export function AppLayout() {
  const account = useGetAccount().data
  const location = useLocation()
  // Polled only while the API is down, so the notice disappears once the server is back.
  const api = useGetVersion({
    query: { refetchInterval: (query) => (query.state.status === 'error' ? 5_000 : false) },
  })

  // When the server comes back, reload whatever failed while it was down.
  const queryClient = useQueryClient()
  const wasDown = useRef(false)
  useEffect(() => {
    if (api.isError) wasDown.current = true
    else if (api.isSuccess && wasDown.current) {
      wasDown.current = false
      void queryClient.refetchQueries({ type: 'active', predicate: (q) => q.state.status === 'error' })
    }
  }, [api.isError, api.isSuccess, queryClient])

  return (
    <div className="flex min-h-screen flex-col">
      <header data-print="hide" className="flex flex-wrap items-center justify-between gap-4 px-4 pt-5 pb-2 md:px-10 md:pt-7">
        {/* The app name is Polish ("I already speak"); the first word in vermilion, as in the mockups. */}
        <Link to="/lessons" lang="pl" className="font-display text-[32px] leading-none font-black tracking-[-0.02em] no-underline">
          <span className="text-vermilion">Już</span>Mówię
        </Link>
        <div className="flex flex-wrap items-center gap-x-5 md:gap-x-8">
          <nav
            aria-label={t.nav.label}
            className="flex flex-wrap gap-x-5 font-display text-base font-medium tracking-[0.03em] uppercase md:gap-x-8"
          >
            {sections.map((s) => (
              <NavLink
                key={s.to}
                to={s.to}
                className={({ isActive }) =>
                  `inline-block pt-3 pb-2.5 no-underline ${isActive ? 'bg-[image:var(--pen-line-red)] bg-[length:100%_5px] bg-bottom bg-no-repeat' : ''}`
                }
              >
                {s.label}
              </NavLink>
            ))}
          </nav>
          {/* Before any way to sign in is configured there is nothing to offer. */}
          {account && canSignIn(account) &&
            (account.signedIn ? (
              <Link to="/account" className="inline-block pt-3 pb-2.5 font-display text-base font-medium tracking-[0.03em] no-underline">
                {account.name ?? t.account.accountFallback}
              </Link>
            ) : (
              <Link
                to="/login"
                state={{ from: location.pathname + location.search }}
                className="inline-block pt-3 pb-2.5 font-display text-base font-medium tracking-[0.03em] uppercase no-underline"
              >
                {t.account.signIn}
              </Link>
            ))}
        </div>
      </header>

      <div className="flex-1">
        <Outlet />
      </div>
      <ScrollRestoration />

      <footer data-print="hide" className="px-4 pb-4 md:px-10">
        <Link to="/privacy" className="btn-quiet">
          {t.account.privacyLink}
        </Link>
      </footer>

      {api.isError && (
        <div
          role="alert"
          data-print="hide"
          className="sticky bottom-0 bg-vermilion-dark px-4 py-3 text-[15px] text-paper md:px-10"
        >
          {t.apiStatus.unavailable}
        </div>
      )}
    </div>
  )
}
