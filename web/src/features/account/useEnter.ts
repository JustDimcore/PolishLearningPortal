import { useQueryClient } from '@tanstack/react-query'
import { useLocation, useNavigate } from 'react-router'
import { getGetAccountQueryKey } from '../../shared/api/generated/account/account.ts'
import { returnPath } from './returnPath.ts'

/** After a sign-in: back to the page the visitor came from, then the header learns who they are. */
export function useEnter() {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const location = useLocation()

  return async () => {
    // Leave first: the sign-in pages send a signed-in visitor to the account page.
    await navigate(returnPath(location.state), { replace: true })
    await queryClient.invalidateQueries({ queryKey: getGetAccountQueryKey() })
  }
}
