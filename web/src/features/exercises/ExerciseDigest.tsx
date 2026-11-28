import type { CheckResponse, Exercise } from '../../shared/api/generated/model'
import { Correction, Sentence } from './ExerciseCard.tsx'

/** A one-line reminder of the exercise with the correction in place. */
export function ExerciseDigest({ exercise, check }: { exercise: Exercise; check: CheckResponse }) {
  const checks = check.answers
  switch (exercise.type) {
    case 'fill-gap':
      return <Sentence compact text={exercise.sentence} gap={<Correction check={checks[0]} />} />
    case 'multiple-choice':
      return exercise.prompt.hasGap ? (
        <Sentence compact text={exercise.prompt} gap={<Correction check={checks[0]} />} />
      ) : (
        <span className="text-lg">
          {exercise.instruction}: <Correction check={checks[0]} />
        </span>
      )
    case 'translation':
      return (
        <span className="text-lg">
          <span className="text-[15px] text-muted">{exercise.source}</span> <Correction check={checks[0]} />
        </span>
      )
    case 'declension-table': {
      const open = exercise.rows.filter((r) => r.given === null)
      return (
        <span className="text-lg">
          <b lang="pl">{exercise.word}</b>:{' '}
          {open.map((row, i) => (
            <span key={row.label}>
              {i > 0 && '; '}
              <span className="text-[15px] text-muted">{row.label}</span> <Correction check={checks[i]} />
            </span>
          ))}
        </span>
      )
    }
  }
}
