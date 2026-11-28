import { useEffect, useRef, useState, type ReactNode } from 'react'
import { t } from '../../i18n/index.ts'
import { explanationUrl } from './exercise.ts'

type Status = 'streaming' | 'done' | 'error' | 'stopped'

/**
 * "Explain more": Claude's explanation arriving as server-sent events ("chunk", then "done" or "error"),
 * shown as it is written. Starts on mount; "Stop" closes the stream.
 */
export function ExplanationStream({ exerciseId, answers }: { exerciseId: string; answers: string[] }) {
  const [text, setText] = useState('')
  const [status, setStatus] = useState<Status>('streaming')
  const source = useRef<EventSource | null>(null)

  useEffect(() => {
    const events = new EventSource(explanationUrl(exerciseId, answers))
    source.current = events
    const finish = (next: Status) => {
      setStatus(next)
      events.close()
    }
    events.addEventListener('chunk', (e) => setText((current) => current + (e as MessageEvent<string>).data))
    events.addEventListener('done', () => finish('done'))
    // Fires both for the server's "error" event and for a dropped connection.
    events.addEventListener('error', () => finish('error'))
    return () => events.close()
    // The answers of a checked exercise never change; the id identifies the request.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [exerciseId])

  return (
    <section aria-label={t.session.explainTitle} className="flex flex-col gap-2 border-l-2 border-ink pl-3">
      <div className="flex items-center gap-3">
        <span className="font-display text-xs tracking-[0.08em] text-muted uppercase">{t.session.explainTitle}</span>
        {status === 'streaming' && (
          <button
            type="button"
            onClick={() => {
              source.current?.close()
              setStatus('stopped')
            }}
            className="cursor-pointer border-0 bg-transparent p-0 font-display text-xs tracking-[0.06em] text-muted uppercase underline underline-offset-4 hover:text-ink"
          >
            {t.session.explainStop}
          </button>
        )}
      </div>
      <div aria-live="polite" className="flex flex-col gap-2 text-base leading-relaxed">
        {/* The CLI takes a while to start; say so until the first words arrive. */}
        {status === 'streaming' && text === '' && <p className="m-0 text-[15px] text-muted">{t.session.explainWaiting}</p>}
        {paragraphs(text)}
        {status === 'streaming' && <span aria-hidden="true" className="animate-pulse">▍</span>}
      </div>
      {status === 'error' && text === '' && <p className="m-0 text-[15px] text-muted">{t.session.explainError}</p>}
    </section>
  )
}

/** Plain-text paragraphs with *italic* for Polish words, the only markup the prompt allows. */
function paragraphs(text: string): ReactNode[] {
  return text
    .split(/\n{2,}/)
    .filter((p) => p.trim() !== '')
    .map((paragraph, i) => (
      <p key={i} className="m-0">
        {paragraph.split(/(\*[^*\n]+\*)/).map((part, j) =>
          part.startsWith('*') && part.endsWith('*') && part.length > 2 ? (
            <i key={j} lang="pl">
              {part.slice(1, -1)}
            </i>
          ) : (
            part
          ),
        )}
      </p>
    ))
}
