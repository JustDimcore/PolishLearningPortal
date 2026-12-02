import { useId, useState, type InputHTMLAttributes, type ReactNode, type Ref } from 'react'
import { t } from '../../i18n/index.ts'

type Props = InputHTMLAttributes<HTMLInputElement> & {
  label: string
  hint?: string
  error?: string
  ref?: Ref<HTMLInputElement>
  children?: ReactNode
}

/** A labelled input with a hint under it; an error replaces the hint. */
export function TextField({ label, hint, error, children, ...input }: Props) {
  const id = useId()
  const note = error ?? hint

  return (
    <div>
      <label htmlFor={id} className="kicker block">
        {label}
      </label>
      <input
        {...input}
        id={id}
        autoCapitalize="none"
        spellCheck={false}
        aria-invalid={error ? true : undefined}
        aria-describedby={note ? `${id}-note` : undefined}
        className="h-11 w-full border-0 bg-transparent bg-[image:var(--pen-line)] bg-[length:100%_6px] bg-bottom bg-no-repeat px-1 font-serif text-lg focus:bg-[image:var(--pen-line-bold)] focus-visible:outline-none"
      />
      {note && (
        <p id={`${id}-note`} className={`mt-1.5 mb-0 text-[15px] ${error ? 'text-vermilion-dark' : 'text-muted'}`}>
          {note}
        </p>
      )}
      {children}
    </div>
  )
}

/** A password input that can be shown: there is no second field to catch a typo. */
export function PasswordField({ label = t.account.passwordLabel, ...props }: Omit<Props, 'label' | 'type'> & { label?: string }) {
  const [shown, setShown] = useState(false)

  return (
    <TextField {...props} label={label} type={shown ? 'text' : 'password'}>
      <label className="mt-2 inline-flex items-center gap-2 text-[15px] text-muted">
        <input type="checkbox" checked={shown} onChange={(e) => setShown(e.target.checked)} />
        {t.account.showPassword}
      </label>
    </TextField>
  )
}
