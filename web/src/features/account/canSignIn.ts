import type { AccountStatus } from '../../shared/api/generated/model'

/** Whether the site offers any way to sign in; when it offers none, there is nothing to show about accounts. */
export function canSignIn(account: AccountStatus): boolean {
  return account.passwords || account.providers.length > 0
}
