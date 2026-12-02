import { t } from '../../i18n/index.ts'

/** The same rules as on the server (Credentials.cs), so that a mistake shows before the request. */
export const loginMaxLength = 32
export const passwordMinLength = 8
export const passwordMaxLength = 128
export const nameMaxLength = 50

export type Registration = { login: string; password: string; name: string }
export type RegistrationErrors = Partial<Record<keyof Registration, string>>

/** What is wrong with a new password, if anything. */
export function newPasswordError(login: string, password: string): string | undefined {
  if (password.length < passwordMinLength || password.length > passwordMaxLength) return t.account.passwordRule
  return password.toLowerCase() === login.toLowerCase() ? t.account.passwordIsLogin : undefined
}

/** Problems of a registration by field; empty when it can be sent. */
export function registrationErrors({ login, password, name }: Registration): RegistrationErrors {
  const errors: RegistrationErrors = {}
  if (!/^[A-Za-z0-9._-]{3,32}$/.test(login)) errors.login = t.account.loginRule
  const passwordError = newPasswordError(login, password)
  if (passwordError) errors.password = passwordError
  if (name.trim().length > nameMaxLength) errors.name = t.account.nameRule
  return errors
}
