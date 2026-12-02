import { useEffect, useRef } from 'react'
import { RecoveryCode } from '../../features/account/RecoveryCode.tsx'
import { useEnter } from '../../features/account/useEnter.ts'
import { t } from '../../i18n/index.ts'

/** The last step of a registration or a recovery: the visitor is signed in and has to save the code before going on. */
export function RecoveryCodePage({ code }: { code: string }) {
  const enter = useEnter()
  const heading = useRef<HTMLHeadingElement>(null)

  // The form that had the focus is gone: let a screen reader start from the new heading.
  useEffect(() => heading.current?.focus(), [])

  return (
    <main className="mx-auto max-w-[880px] px-4 pt-10 pb-18 md:px-10">
      <div className="kicker">{t.account.loginKicker}</div>
      <h1
        ref={heading}
        tabIndex={-1}
        className="mt-2 mb-6 font-display text-4xl leading-tight font-black tracking-tight uppercase focus:outline-none"
      >
        {t.account.codeTitle}
      </h1>
      <RecoveryCode code={code} />
      <div className="mt-10">
        <button type="button" onClick={() => void enter()} className="btn-pen font-bold">
          {t.account.codeContinue}
        </button>
      </div>
    </main>
  )
}
