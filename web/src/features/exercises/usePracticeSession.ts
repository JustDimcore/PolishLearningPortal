import { useQuery, useQueryClient } from '@tanstack/react-query'
import { checkAnswer, startSession } from '../../shared/api/generated/exercises/exercises.ts'
import type { Exercise, StartSessionParams } from '../../shared/api/generated/model'
import {
  discardSession,
  finishSession,
  getSession,
  listMistakes,
  saveSession,
  type PracticeSession,
} from '../../shared/storage/db.ts'

export const sessionQueryKey = (key: string) => ['local', 'session', key] as const

/** Thrown when a repeat session is asked for mistakes that have all been corrected meanwhile. */
export class NothingToRepeat extends Error {
  constructor() {
    super('All requested mistakes are already resolved')
    this.name = 'NothingToRepeat'
  }
}

/**
 * Keeps only exercises whose mistake is still open: once answered correctly, a mistake leaves the repeat
 * rotation, so "repeat" never cycles through the same, already fixed exercises.
 */
async function openMistakeIds(ids: string) {
  const open = new Set((await listMistakes()).filter((m) => !m.resolved).map((m) => m.exerciseId))
  return ids.split(',').filter((id) => open.has(id))
}

/**
 * The session stored under `key`, started on the server when there is none yet, so a reload resumes it.
 * Answers are checked by the server and the session is saved after each one.
 */
export function usePracticeSession(key: string, params: StartSessionParams) {
  const queryClient = useQueryClient()
  const queryKey = sessionQueryKey(key)

  const query = useQuery({
    queryKey,
    staleTime: Infinity,
    // Storage is the source of truth: drop the in-memory copy on leaving, so a session finished earlier
    // never comes back from the cache (not even for a moment) and each visit re-reads IndexedDB.
    gcTime: 0,
    queryFn: async ({ signal }): Promise<PracticeSession> => {
      const stored = await getSession(key)
      // A finished session is history: coming back starts over. (Older data kept finished sessions here.)
      if (stored && !stored.finishedAt) return stored
      if (stored) await discardSession(key)
      let request = params
      if (params.ids !== undefined) {
        const ids = await openMistakeIds(params.ids)
        if (ids.length === 0) throw new NothingToRepeat()
        request = { ids: ids.join(',') }
      }
      const started = await startSession(request, { signal })
      const session: PracticeSession = {
        key,
        lesson: started.lesson ?? null,
        exercises: started.exercises,
        results: {},
        startedAt: new Date().toISOString(),
      }
      await saveSession(session)
      return session
    },
  })

  async function answer(exercise: Exercise, answers: string[], signal?: AbortSignal) {
    const session = query.data
    if (!session) return
    const check = await checkAnswer(exercise.id, { answers }, { signal })
    let updated: PracticeSession = {
      ...session,
      results: { ...session.results, [exercise.id]: { answers, check, at: new Date().toISOString() } },
    }
    const complete = updated.exercises.every((e) => updated.results[e.id])
    if (complete) updated = await finishSession(updated)
    else await saveSession(updated)
    queryClient.setQueryData(queryKey, updated)
    if (complete) await queryClient.invalidateQueries({ queryKey: ['local', 'mistakes'] })
  }

  /** Drops the stored session; the query then starts a new one. */
  async function restart() {
    await discardSession(key)
    await queryClient.resetQueries({ queryKey })
  }

  return { ...query, answer, restart }
}
