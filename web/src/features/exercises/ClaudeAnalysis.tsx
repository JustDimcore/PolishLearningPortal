import { useQuery } from '@tanstack/react-query'
import { t } from '../../i18n/index.ts'
import { analyzeMistake } from '../../shared/api/generated/exercises/exercises.ts'
import { RichText } from '../content/RichText.tsx'

/**
 * Claude's analysis of a wrong answer, under the teacher's note. Loaded once per exercise and answer;
 * the server caches it too, so the same mistake costs one Claude call.
 */
export function ClaudeAnalysis({ exerciseId, answers }: { exerciseId: string; answers: string[] }) {
  const analysis = useQuery({
    queryKey: ['claude', 'analysis', exerciseId, answers],
    queryFn: ({ signal }) => analyzeMistake(exerciseId, { answers }, { signal }),
    staleTime: Infinity,
    retry: false,
  })

  return (
    <section aria-label={t.session.analysisTitle} aria-busy={analysis.isPending} className="flex flex-col gap-1 border-l-2 border-cobalt pl-3">
      <div className="font-display text-xs tracking-[0.08em] text-muted uppercase">{t.session.analysisTitle}</div>
      {analysis.isPending && <p className="m-0 text-[15px] text-muted">{t.session.analysisLoading}</p>}
      {analysis.isError && (
        <p className="m-0 text-[15px] text-muted">
          {t.session.analysisError}{' '}
          <button
            type="button"
            onClick={() => void analysis.refetch()}
            className="cursor-pointer border-0 bg-transparent p-0 font-serif text-[15px] text-ink underline underline-offset-4"
          >
            {t.session.retry}
          </button>
        </p>
      )}
      {analysis.data && (
        <>
          <p className="m-0 font-semibold">{analysis.data.summary}</p>
          <p className="m-0 text-base leading-relaxed">
            <RichText spans={analysis.data.explanation} />
          </p>
        </>
      )}
    </section>
  )
}
