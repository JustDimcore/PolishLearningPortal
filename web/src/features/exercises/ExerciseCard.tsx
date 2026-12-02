import { useEffect, useRef, useState, type FormEvent, type KeyboardEvent, type ReactNode } from 'react'
import { format, t } from '../../i18n/index.ts'
import type {
  AnswerCheck,
  ExerciseDeclensionTableExercise,
  Exercise,
  ExerciseFillGapExercise,
  GapText,
  ExerciseMultipleChoiceExercise,
} from '../../shared/api/generated/model'
import type { ExerciseResult } from '../../shared/storage/db.ts'
import { RichText } from '../content/RichText.tsx'
import { ExplanationStream } from './ExplanationStream.tsx'
import { gapCount } from './exercise.ts'

type Props = {
  exercise: Exercise
  result: ExerciseResult | undefined
  /** Sends the answers for checking; an empty list means "I don't know". The signal cancels a slow check. */
  onSubmit: (answers: string[], signal: AbortSignal) => Promise<void>
  onNext: () => void
  isLast: boolean
}

/** One exercise: the task, the answer controls, then the verdict in place (role="status"). */
export function ExerciseCard({ exercise, result, onSubmit, onNext, isLast }: Props) {
  // The card is keyed by exercise id, so the draft starts empty for every exercise.
  const [draft, setDraft] = useState<string[]>(() => Array.from({ length: gapCount(exercise) }, () => ''))
  const [pending, setPending] = useState(false)
  const [failed, setFailed] = useState(false)
  const [explaining, setExplaining] = useState(false)
  const pendingCheck = useRef<AbortController | null>(null)
  const checked = result?.check

  // After the check, "Next" takes the focus so Enter moves on. autoFocus is not enough: React reuses the
  // "Check" button element for "Next", and the answer field was disabled while checking, leaving focus on <body>.
  const nextButton = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    if (checked) nextButton.current?.focus()
  }, [checked])
  const isTranslation = exercise.type === 'translation'

  async function submit(answers: string[]) {
    const controller = new AbortController()
    pendingCheck.current = controller
    setPending(true)
    setFailed(false)
    try {
      await onSubmit(answers, controller.signal)
    } catch {
      if (!controller.signal.aborted) setFailed(true)
    } finally {
      pendingCheck.current = null
      setPending(false)
    }
  }

  // Set when "Check" is pressed with an empty field: the hint says what is missing instead of a dead button.
  const [missing, setMissing] = useState(false)

  function handleSubmit(event: FormEvent) {
    event.preventDefault()
    if (checked) {
      onNext()
      return
    }
    const empty = draft.findIndex((a) => a.trim() === '')
    if (empty === -1) {
      void submit(draft)
    } else {
      setMissing(true)
      inputs.current[empty]?.focus()
    }
  }

  const setAnswer = (index: number, value: string) => {
    setMissing(false)
    setDraft((d) => d.map((a, i) => (i === index ? value : a)))
  }
  const answers = checked?.answers
  const isChoice = exercise.type === 'multiple-choice'

  // Text inputs register here so the Polish letter buttons can type into the last focused one.
  const inputs = useRef<(HTMLInputElement | null)[]>([])
  const lastFocused = useRef(0)
  const inputProps = (index: number): InputProps => ({
    ref: (el) => {
      inputs.current[index] = el
    },
    onFocus: () => {
      lastFocused.current = index
    },
    'aria-describedby': missing ? missingHintId : undefined,
  })
  const missingHintId = `${exercise.id}-missing`

  function insertLetter(letter: string) {
    const index = lastFocused.current
    const input = inputs.current[index]
    if (!input) return
    const start = input.selectionStart ?? input.value.length
    const end = input.selectionEnd ?? start
    setAnswer(index, input.value.slice(0, start) + letter + input.value.slice(end))
    requestAnimationFrame(() => {
      input.focus()
      input.setSelectionRange(start + letter.length, start + letter.length)
    })
  }

  return (
    <form onSubmit={handleSubmit} className="flex flex-col">
      <div className="pt-2">
        {/* The instruction stays quieter than the Polish sentence: the eye goes to the task itself. */}
        <h1 className="mt-0 mb-5 font-display text-[15px] leading-tight font-bold tracking-[0.06em] uppercase">
          {exercise.instruction}
        </h1>
        {/* The task as one group: base form, sentence, translation right under it. */}
        <div className="flex flex-col gap-2">
        {exercise.type === 'fill-gap' && (
          <FillGap
            exercise={exercise}
            value={draft[0]}
            onChange={(v) => setAnswer(0, v)}
            check={answers?.[0]}
            disabled={!!checked || pending}
            input={inputProps(0)}
          />
        )}
        {exercise.type === 'multiple-choice' && (
          <Choice
            exercise={exercise}
            picked={draft[0]}
            onPick={(option) => {
              setAnswer(0, option)
              void submit([option])
            }}
            check={answers?.[0]}
            disabled={!!checked || pending}
          />
        )}
        {exercise.type === 'declension-table' && (
          <Table exercise={exercise} values={draft} onChange={setAnswer} checks={answers} disabled={!!checked || pending} input={inputProps} />
        )}
        {exercise.type === 'translation' && (
          <Translation
            source={exercise.source}
            value={draft[0]}
            onChange={(v) => setAnswer(0, v)}
            check={answers?.[0]}
            disabled={!!checked || pending}
            input={inputProps(0)}
          />
        )}
        {/* A table shows the translation in its caption. */}
        {exercise.translation && exercise.type !== 'declension-table' && (
          <p className="m-0 text-[15px] text-muted">{exercise.translation}</p>
        )}
        </div>
        {!checked && !isChoice && (
          <div className="mt-6">
            <PolishLetters onInsert={insertLetter} disabled={pending} />
          </div>
        )}
      </div>

      {/* The verdict and the actions follow the task after some space: no rule, no tinted box. */}
      <div className="mt-8 flex flex-col gap-5">
        {/* Always rendered, so screen readers announce the verdict when it appears. */}
        <div role="status" className="flex flex-col items-start gap-3 empty:hidden">
          {checked && (
            <>
              <VerdictLabel verdict={checked.verdict} />
              <LetterSlips checks={checked.answers} />
              {checked.verdict === 'pending' && <p className="m-0 text-base text-muted">{t.session.pendingNote}</p>}
              <p className="m-0 text-base leading-relaxed">
                <RichText spans={checked.explanation} />
              </p>
              {/* What is wrong with this particular answer, after the general rule. Older saved results have none. */}
              {checked.details && (
                <p className="m-0 text-base leading-relaxed">
                  <RichText spans={checked.details} />
                </p>
              )}
            </>
          )}
        </div>
        {checked && explaining && <ExplanationStream exerciseId={exercise.id} answers={result.answers} />}
        {pending && isTranslation && (
          <p role="status" className="m-0 flex items-center gap-3 text-[15px] text-muted">
            {t.session.claudeChecking}
            <button
              type="button"
              onClick={() => pendingCheck.current?.abort()}
              className="cursor-pointer border-0 bg-transparent p-0 font-serif text-[15px] text-ink underline underline-offset-4"
            >
              {t.session.cancel}
            </button>
          </p>
        )}
        {failed && (
          <p role="alert" className="m-0 text-vermilion-dark">
            {t.session.checkError}
          </p>
        )}
        {missing && !checked && (
          <p id={missingHintId} className="m-0 text-sm text-vermilion-dark">
            {t.session.missingAnswer}
          </p>
        )}
        <div className="flex flex-wrap items-center gap-4">
          {checked ? (
            <>
              <button ref={nextButton} type="submit" className={primaryButton}>
                {isLast ? t.session.finish : t.session.next}
              </button>
              {/* Offered only where Claude runs (a local run) and the answer has no details yet. */}
              {checked.canExplain && !explaining && (
                <button type="button" onClick={() => setExplaining(true)} className={tertiaryButton}>
                  {t.session.explainMore}
                </button>
              )}
            </>
          ) : (
            <>
              {/* A choice is checked as soon as an option is picked. */}
              {!isChoice && (
                <button type="submit" disabled={pending} className={primaryButton}>
                  {pending ? t.session.checking : t.session.check}
                </button>
              )}
              <button type="button" disabled={pending} onClick={() => void submit([])} className={tertiaryButton}>
                {t.session.dontKnow}
              </button>
            </>
          )}
          {isChoice && !checked ? (
            pending && <span className="text-xs text-muted">{t.session.checking}</span>
          ) : (
            <span className="hidden text-xs text-muted md:inline">
              <kbd className="font-display text-[11px] font-bold tracking-[0.06em]">ENTER</kbd> {checked ? t.session.enterNext : t.session.enterCheck}
            </span>
          )}
        </div>
      </div>
    </form>
  )
}

/** The main action: a pen-drawn outline, heavier type than anything else in the row. */
const primaryButton = 'btn-pen font-bold'
/** A secondary way out ("I don't know"): underlined text, not another button. */
const tertiaryButton = 'btn-quiet'

/** The verdict as a badge; the symbol repeats what the colour says. */
function VerdictLabel({ verdict }: { verdict: AnswerCheck['verdict'] }) {
  const outlined = 'bg-[image:var(--pen-box)] bg-[length:100%_100%] bg-no-repeat'
  const badge = 'inline-flex h-8 -rotate-1 items-center gap-1.5 px-3 font-display text-sm font-medium tracking-[0.06em] uppercase'
  switch (verdict) {
    case 'correct':
      return <span className={`${badge} bg-ink text-paper`}>{t.session.resultCorrect}</span>
    case 'almost':
      return <span className={`${badge} ${outlined} text-ink`}>{t.session.resultAlmost}</span>
    case 'wrong':
      return <span className={`${badge} bg-vermilion-dark text-paper`}>{t.session.resultWrong}</span>
    case 'skipped':
      return <span className={`${badge} ${outlined} text-muted`}>{t.session.resultSkipped}</span>
    case 'pending':
      return <span className={`${badge} ${outlined} text-muted`}>{t.session.resultPending}</span>
  }
}

/** For a diacritics slip, the exact letters: "e вместо ę". Shown only when the server found such letters. */
function LetterSlips({ checks }: { checks: AnswerCheck[] }) {
  const slips = checks
    // Results saved before letter hints existed have no "letters".
    .flatMap((c) => c.letters ?? [])
    .filter((s, i, all) => all.findIndex((o) => o.expected === s.expected && o.given === s.given) === i)
  if (slips.length === 0) return null
  return (
    <p className="m-0 text-base">
      {t.session.letterSlips}{' '}
      {slips.map((slip, i) => (
        <span key={`${slip.expected}${slip.given}`}>
          {i > 0 && ', '}
          <b lang="pl">{slip.given}</b> {t.session.letterInsteadOf}{' '}
          <b lang="pl" className="text-cobalt">
            {slip.expected}
          </b>
        </span>
      ))}
    </p>
  )
}

/** The learner's answer and the correction, or the confirmed answer when it was right. */
export function Correction({ check }: { check: AnswerCheck }) {
  if (check.verdict === 'pending') {
    // Not judged yet: the answer stands as typed, the reference beside it for comparison, nothing struck out.
    return (
      <span className="flex flex-col">
        <span lang="pl" className="font-semibold text-ink">
          <span className="sr-only">{t.session.yourAnswer} </span>
          {check.given}
        </span>
        <span className="text-[0.8em] text-muted">
          {t.session.reference} <span lang="pl">{check.expected}</span>
        </span>
      </span>
    )
  }
  if (check.verdict === 'correct') {
    return (
      <ins lang="pl" className="font-semibold text-ink no-underline">
        {check.given}
        <span aria-hidden="true" className="ml-1 text-[0.8em]">
          ✓
        </span>
      </ins>
    )
  }
  const slipped = check.given ? slippedLetters(check.given, check.expected) : null
  if (slipped) {
    // Only the diacritics differ: the right form with those letters marked, nothing struck out.
    return (
      <ins lang="pl" className="font-semibold text-ink no-underline">
        <span className="sr-only">
          {t.session.yourAnswer} {check.given}, {t.session.correctAnswer}{' '}
        </span>
        {[...check.expected].map((letter, i) =>
          slipped.has(i) ? (
            <b key={i} className="text-cobalt underline decoration-cobalt decoration-2 underline-offset-4">
              {letter}
            </b>
          ) : (
            letter
          ),
        )}
      </ins>
    )
  }
  if (check.given && /\s/.test(check.expected.trim())) return <PhraseCorrection given={check.given} expected={check.expected} />
  return (
    <span lang="pl">
      {check.given && (
        <>
          <del className="text-muted decoration-vermilion-dark decoration-2">
            <span className="sr-only">{t.session.yourAnswer} </span>
            {check.given}
          </del>{' '}
        </>
      )}
      <ins className="font-semibold text-cobalt underline decoration-cobalt decoration-2 underline-offset-4">
        <span className="sr-only">{t.session.correctAnswer} </span>
        {check.expected}
      </ins>
    </span>
  )
}

/**
 * Positions in `expected` whose letter differs from `given` only by a diacritic (e and ę, z and ż),
 * or null when the answers differ in anything else (then the whole word is corrected).
 */
function slippedLetters(given: string, expected: string): Set<number> | null {
  // The final full stop is not part of the answer (the check ignores it too); positions stay valid for `expected`.
  const bare = (text: string) => [...text.trim().toLowerCase().replace(/[.!?…]+$/, '')]
  const a = bare(given)
  const b = bare(expected)
  if (a.length !== b.length) return null
  const plain = (c: string) => c.normalize('NFD').replace(/\p{M}/gu, '').replace('ł', 'l')
  const slipped = new Set<number>()
  for (let i = 0; i < b.length; i++) {
    if (a[i] === b[i]) continue
    if (plain(a[i]) !== plain(b[i])) return null
    slipped.add(i)
  }
  return slipped.size > 0 ? slipped : null
}

const wordKey = (word: string) => word.toLowerCase().replace(/[.,!?;:…]/g, '')

/** Indexes of the words two phrases share, in order (longest common subsequence). */
function commonWords(a: string[], b: string[]): [Set<number>, Set<number>] {
  const table = Array.from({ length: a.length + 1 }, () => new Array<number>(b.length + 1).fill(0))
  for (let i = a.length - 1; i >= 0; i--)
    for (let j = b.length - 1; j >= 0; j--)
      table[i][j] = wordKey(a[i]) === wordKey(b[j]) ? table[i + 1][j + 1] + 1 : Math.max(table[i + 1][j], table[i][j + 1])
  const inA = new Set<number>()
  const inB = new Set<number>()
  for (let i = 0, j = 0; i < a.length && j < b.length; ) {
    if (wordKey(a[i]) === wordKey(b[j])) {
      inA.add(i++)
      inB.add(j++)
    } else if (table[i + 1][j] >= table[i][j + 1]) i++
    else j++
  }
  return [inA, inB]
}

/** A phrase (a translation): only the words that differ are struck out and marked, not the whole sentence. */
function PhraseCorrection({ given, expected }: { given: string; expected: string }) {
  const a = given.trim().split(/\s+/)
  const b = expected.trim().split(/\s+/)
  const [keptA, keptB] = commonWords(a, b)
  return (
    <span lang="pl" className="flex flex-col">
      <span className="text-[0.8em] text-muted">
        <span className="sr-only">{t.session.yourAnswer} </span>
        {a.map((word, i) => (
          <span key={i}>
            {i > 0 && ' '}
            {keptA.has(i) ? word : <del className="decoration-vermilion-dark decoration-2">{word}</del>}
          </span>
        ))}
      </span>
      <ins className="font-semibold text-ink no-underline">
        <span className="sr-only">{t.session.correctAnswer} </span>
        {b.map((word, i) => (
          <span key={i}>
            {i > 0 && ' '}
            {keptB.has(i) ? word : <b className="text-cobalt underline decoration-cobalt decoration-2 underline-offset-4">{word}</b>}
          </span>
        ))}
      </ins>
    </span>
  )
}

/** A sentence with its gap; `compact` is the smaller size used in lists (summary, "My mistakes"). */
export function Sentence({ text, gap, compact = false }: { text: GapText; gap: ReactNode; compact?: boolean }) {
  // Keep punctuation right after the gap on the same line as the gap ("___." never wraps before the dot).
  const [first, ...rest] = text.after
  const punctuation = first?.text.match(/^[.,!?;:…]+/)?.[0] ?? ''
  const after = punctuation ? [{ ...first, text: first.text.slice(punctuation.length) }, ...rest] : text.after
  return (
    <p lang="pl" className={`m-0 ${compact ? 'text-lg leading-relaxed' : 'text-2xl leading-[1.9] md:text-[30px]'}`}>
      <RichText spans={text.before} />
      {text.hasGap && (
        <span className="whitespace-nowrap">
          {gap}
          {punctuation}
        </span>
      )}
      <RichText spans={after} />
    </p>
  )
}

/** An answer field drawn as an underlined gap in the line, not as a box. */
const inputClass =
  'h-[1.5em] border-0 bg-[image:var(--pen-line-bold)] bg-[length:100%_6px] bg-bottom bg-no-repeat px-1 pt-0 pb-1 align-baseline font-serif text-[length:inherit] leading-none text-ink focus:bg-[image:var(--pen-line-cobalt)] focus-visible:outline-none disabled:opacity-100'

type InputProps = {
  ref: (el: HTMLInputElement | null) => void
  onFocus: () => void
  'aria-describedby': string | undefined
}

const POLISH_LETTERS = ['ą', 'ć', 'ę', 'ł', 'ń', 'ó', 'ś', 'ź', 'ż']

/** Buttons for the Polish letters an English keyboard lacks; they type into the last focused input. */
function PolishLetters({ onInsert, disabled }: { onInsert: (letter: string) => void; disabled: boolean }) {
  // One Tab stop for the whole row (roving tabindex): Tab goes on to "Check", arrows move between letters.
  const [active, setActive] = useState(0)
  const buttons = useRef<(HTMLButtonElement | null)[]>([])

  function move(event: KeyboardEvent<HTMLButtonElement>, index: number) {
    const step = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[event.key]
    const target = step ? (index + step + POLISH_LETTERS.length) % POLISH_LETTERS.length
      : event.key === 'Home' ? 0
      : event.key === 'End' ? POLISH_LETTERS.length - 1
      : null
    if (target === null) return
    event.preventDefault()
    setActive(target)
    buttons.current[target]?.focus()
  }

  return (
    // Phones get a full-width row of larger targets; on desktop the buttons stay small.
    <div role="group" aria-label={t.session.letters} className="grid grid-cols-9 gap-1 md:flex md:flex-wrap">
      {POLISH_LETTERS.map((letter, index) => (
        <button
          key={letter}
          ref={(el) => {
            buttons.current[index] = el
          }}
          type="button"
          lang="pl"
          tabIndex={index === active ? 0 : -1}
          onKeyDown={(e) => move(e, index)}
          disabled={disabled}
          aria-label={format(t.session.insertLetter, { letter })}
          // Keep the focus (and the caret) in the input while clicking.
          onMouseDown={(e) => e.preventDefault()}
          onClick={() => onInsert(letter)}
          className="h-10 cursor-pointer border-0 bg-transparent font-serif text-xl leading-none text-ink hover:text-vermilion-dark disabled:opacity-50 md:h-8 md:w-8"
        >
          {letter}
        </button>
      ))}
    </div>
  )
}

type FillGapProps = {
  exercise: ExerciseFillGapExercise
  value: string
  onChange: (value: string) => void
  check?: AnswerCheck
  disabled: boolean
  input: InputProps
}

function FillGap({ exercise, value, onChange, check, disabled, input }: FillGapProps) {
  return (
    <>
      <div className="tape mb-2 inline-flex -rotate-1 items-baseline gap-1.5 self-start px-4 py-1.5 text-[15px] text-muted">
        {t.session.base}{' '}
        <b lang="pl" className="font-display text-lg font-black text-ink">
          {exercise.base}
        </b>
      </div>
      <Sentence
        text={exercise.sentence}
        gap={
          check ? (
            <Correction check={check} />
          ) : (
            <label className="mr-0.5 ml-1 inline-block align-baseline">
              <span className="sr-only">{t.session.answerLabel}</span>
              <input
                {...input}
                lang="pl"
                autoFocus
                enterKeyHint="done"
                autoComplete="off"
                spellCheck={false}
                value={value}
                disabled={disabled}
                onChange={(e) => onChange(e.target.value)}
                className={`${inputClass} field-sizing-content min-w-[6ch] max-w-[14ch]`}
              />
            </label>
          )
        }
      />
    </>
  )
}

type TranslationProps = {
  source: string
  value: string
  onChange: (value: string) => void
  check?: AnswerCheck
  disabled: boolean
  input: InputProps
}

/** The Russian sentence, then a full-width line for the Polish translation (or the corrected one after the check). */
function Translation({ source, value, onChange, check, disabled, input }: TranslationProps) {
  return (
    <>
      <p className={`m-0 leading-snug ${check ? 'text-lg text-muted' : 'text-2xl'}`}>{source}</p>
      {check ? (
        <p lang="pl" className="m-0 text-2xl leading-relaxed">
          <Correction check={check} />
        </p>
      ) : (
        <label className="mt-2 block">
          <span className="sr-only">{t.session.translationLabel}</span>
          <input
            {...input}
            lang="pl"
            autoFocus
            enterKeyHint="done"
            autoComplete="off"
            spellCheck={false}
            value={value}
            disabled={disabled}
            onChange={(e) => onChange(e.target.value)}
            placeholder={t.session.translationLabel}
            className={`${inputClass} w-full text-xl placeholder:text-base placeholder:text-muted`}
          />
        </label>
      )}
    </>
  )
}

type ChoiceProps = {
  exercise: ExerciseMultipleChoiceExercise
  picked: string
  onPick: (option: string) => void
  check?: AnswerCheck
  disabled: boolean
}

function Choice({ exercise, picked, onPick, check, disabled }: ChoiceProps) {
  const gap = check ? <Correction check={check} /> : <span className="inline-block min-w-16 bg-[image:var(--pen-line-bold)] bg-[length:100%_6px] bg-bottom bg-no-repeat px-1 pb-1">{picked || ' '}</span>
  return (
    <>
      <Sentence text={exercise.prompt} gap={gap} />
      <div role="group" aria-label={exercise.instruction} className="flex flex-wrap gap-2.5">
        {exercise.options.map((option) => {
          // After the check the correction is shown once, in the sentence; all options fade alike (disabled).
          const look = !check && option === picked ? 'font-semibold bg-[image:var(--pen-box-bold)]!' : ''
          return (
            <button
              key={option}
              type="button"
              lang="pl"
              disabled={disabled}
              aria-pressed={option === picked}
              onClick={() => onPick(option)}
              className={`btn-pen px-5 font-serif text-lg tracking-normal normal-case ${look}`}
            >
              {option}
            </button>
          )
        })}
      </div>
    </>
  )
}

type TableProps = {
  exercise: ExerciseDeclensionTableExercise
  values: string[]
  onChange: (index: number, value: string) => void
  checks?: AnswerCheck[]
  disabled: boolean
  input: (index: number) => InputProps
}

function Table({ exercise, values, onChange, checks, disabled, input }: TableProps) {
  // Position of each open row among the answers (null for rows given as hints).
  const answerIndex = exercise.rows.map((_, i) =>
    exercise.rows[i].given === null ? exercise.rows.slice(0, i).filter((r) => r.given === null).length : null,
  )
  return (
    <table className="table-grid w-full max-w-[560px] text-xl">
      <caption className="pb-4 text-left">
        <span className="tape inline-flex -rotate-1 items-baseline gap-1.5 px-4 py-1.5 text-[15px] text-muted">
          {t.session.base}{' '}
          <b lang="pl" className="font-display text-lg font-black text-ink">
            {exercise.word}
          </b>
          {exercise.translation && <span>— {exercise.translation}</span>}
        </span>
      </caption>
      <tbody>
        {exercise.rows.map((row, i) => {
          const index = answerIndex[i] ?? 0
          return (
            <tr key={row.label}>
              <th scope="row" className="w-2/5 px-3 py-2.5 text-left align-middle text-base font-normal text-muted">
                {row.label}
              </th>
              <td lang="pl" className="px-3 py-2.5">
                {row.given !== null ? (
                  row.given
                ) : checks ? (
                  <Correction check={checks[index]} />
                ) : (
                  <label>
                    <span className="sr-only">{row.label}</span>
                    <input
                      {...input(index)}
                      lang="pl"
                      autoFocus={index === 0}
                      enterKeyHint={index === values.length - 1 ? 'done' : 'next'}
                      autoComplete="off"
                      spellCheck={false}
                      value={values[index]}
                      disabled={disabled}
                      onChange={(e) => onChange(index, e.target.value)}
                      className={`${inputClass} w-full max-w-[12ch]`}
                    />
                  </label>
                )}
              </td>
            </tr>
          )
        })}
      </tbody>
    </table>
  )
}
