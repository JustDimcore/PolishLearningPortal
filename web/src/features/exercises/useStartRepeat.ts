import { useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import { discardSession } from '../../shared/storage/db.ts'
import { sessionQueryKey } from './usePracticeSession.ts'

/** Key of the session built from chosen exercises (repeating mistakes). */
export const REPEAT_KEY = 'repeat'

/** Starts a fresh session of the given exercises, replacing any unfinished repeat session. */
export function useStartRepeat() {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  return async (ids: string[]) => {
    await discardSession(REPEAT_KEY)
    await queryClient.resetQueries({ queryKey: sessionQueryKey(REPEAT_KEY) })
    await navigate(`/exercises/repeat?ids=${ids.map(encodeURIComponent).join(',')}`)
  }
}
