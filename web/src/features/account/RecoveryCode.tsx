import { useState } from 'react'
import { t } from '../../i18n/index.ts'

type CopyState = 'idle' | 'copied' | 'failed'

/** A recovery code, shown this once, with a copy button. */
export function RecoveryCode({ code }: { code: string }) {
  const [copy, setCopy] = useState<CopyState>('idle')

  const copyCode = async () => {
    try {
      await navigator.clipboard.writeText(code)
      setCopy('copied')
    } catch {
      setCopy('failed')
    }
  }

  return (
    <div>
      <p className="m-0 max-w-[600px] text-[17px] leading-relaxed">{t.account.codeNote}</p>
      <p className="mt-5 mb-0">
        <code className="tape inline-block px-4 py-2 font-display text-[22px] font-bold tracking-[0.04em] break-all select-all">{code}</code>
      </p>
      <div className="mt-4 flex flex-wrap items-center gap-x-5 gap-y-2">
        <button type="button" onClick={() => void copyCode()} className="btn-quiet">
          {t.account.codeCopy}
        </button>
        <span role="status" className="text-[15px] text-muted">
          {copy === 'copied' && t.account.codeCopied}
          {copy === 'failed' && t.account.codeCopyFailed}
        </span>
      </div>
    </div>
  )
}
