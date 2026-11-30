import type { ReactNode } from 'react'
import type {
  ContentBlock,
  ContentBlockCardBlock,
  ContentBlockDialogueBlock,
  ContentBlockExamplesBlock,
  ContentBlockTableBlock,
} from '../../shared/api/generated/model'
import { cellId } from './cellId.ts'
import { RichText } from './RichText.tsx'

type Props = {
  sectionId: string
  blocks: readonly ContentBlock[]
}

/**
 * Renders the blocks of one section. A card is shown side by side with the block that follows it
 * (a shopping list next to the dialogue that uses it).
 */
export function ContentBlocks({ sectionId, blocks }: Props) {
  const items: ReactNode[] = []
  for (let i = 0; i < blocks.length; i++) {
    const block = blocks[i]
    const next = blocks[i + 1]
    if (block.type === 'card' && next) {
      items.push(
        <div key={i} className="flex flex-wrap items-start gap-11">
          <Card block={block} />
          <div className="min-w-0 flex-[1_1_360px]">
            <Block block={next} index={i + 1} sectionId={sectionId} />
          </div>
        </div>,
      )
      i++
    } else {
      items.push(<Block key={i} block={block} index={i} sectionId={sectionId} />)
    }
  }
  return <div className="flex flex-col gap-4">{items}</div>
}

function Block({ block, index, sectionId }: { block: ContentBlock; index: number; sectionId: string }) {
  switch (block.type) {
    case 'paragraph':
      return (
        <p className="m-0 text-[17px] leading-relaxed">
          <RichText spans={block.content} />
        </p>
      )
    case 'note':
      return (
        <p className="m-0 text-[15px] leading-normal text-muted">
          {/* Lora has no "↳" glyph; the system font draws it properly. */}
          <span aria-hidden="true" className="font-sans">↳ </span>
          <RichText spans={block.content} />
        </p>
      )
    case 'list':
      return (
        <ul className="m-0 list-disc pl-5 text-[17px] leading-normal">
          {block.items.map((item, i) => (
            <li key={i}>
              <RichText spans={item.content} />
            </li>
          ))}
        </ul>
      )
    case 'table':
      return <Table block={block} id={(row, column) => cellId(sectionId, index, row, column)} />
    case 'examples':
      return <Examples block={block} />
    case 'dialogue':
      return <Dialogue block={block} />
    case 'card':
      return <Card block={block} />
  }
}

function Examples({ block }: { block: ContentBlockExamplesBlock }) {
  return (
    // No rules between examples: spacing separates them, as on paper.
    <dl className="m-0 flex flex-col gap-4">
      {block.items.map((item, i) => (
        <div key={i} className="flex flex-wrap gap-x-6 gap-y-1">
          <dt className="kicker flex-[0_0_200px] pt-1.5">{item.label}</dt>
          <dd className="m-0 flex-[1_1_300px]">
            <span lang="pl" className="block text-[17px]">
              <RichText spans={item.text} />
            </span>
            <span className="block text-[15px] text-muted">
              <RichText spans={item.translation} />
            </span>
          </dd>
        </div>
      ))}
    </dl>
  )
}

function Table({ block, id }: { block: ContentBlockTableBlock; id: (row: number, column: number) => string }) {
  // Italic in a data cell is an aside ("(but chleba)"): muted and smaller than the forms themselves.
  const cell =
    'scroll-mt-24 px-2 py-2.5 align-top first:pl-0 target:bg-kraft target:bg-[image:var(--pen-box-bold)] target:bg-[length:100%_100%] target:bg-no-repeat [&_i]:text-sm [&_i]:text-muted'
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[520px] border-collapse text-base">
        <thead>
          {/* One hand-drawn line under the head; rows are separated by space, not rules. */}
          <tr className="bg-[image:var(--pen-line)] bg-[length:100%_6px] bg-bottom bg-no-repeat text-left font-display text-[13px] tracking-[0.08em] text-muted uppercase">
            {block.header.cells.map((c, i) => (
              <th key={i} scope="col" className="px-2 pt-1 pb-3 font-bold first:pl-0">
                <RichText spans={c.content} />
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {block.rows.map((row, r) => (
            <tr key={r}>
              {row.cells.map((c, i) =>
                block.hasRowHeaders && i === 0 ? (
                  <th key={i} scope="row" className="py-2.5 pr-4 text-left align-top text-[15px] font-normal text-muted [&_b]:block [&_b]:font-display [&_b]:text-base [&_b]:text-ink">
                    <RichText spans={c.content} />
                  </th>
                ) : (
                  <td key={i} id={id(r, i)} className={cell}>
                    <RichText spans={c.content} />
                  </td>
                ),
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function Dialogue({ block }: { block: ContentBlockDialogueBlock }) {
  return (
    <div className="flex flex-col gap-2.5">
      {block.caption && <div className="kicker">{block.caption}</div>}
      {block.lines.map((line, i) => (
        <div key={i}>
          <p className="m-0 text-[17px] leading-snug">
            <span aria-hidden="true" className="font-semibold text-vermilion-dark">
              —{' '}
            </span>
            <span lang="pl">
              <RichText spans={line.text} />
            </span>
          </p>
          {line.translation && (
            <p className="m-0 ml-[1.1em] text-[15px] text-muted">
              <RichText spans={line.translation} />
            </p>
          )}
          {line.remark && (
            <p className="m-0 mt-0.5 ml-[1.1em] font-hand text-[19px] leading-tight font-semibold text-muted">
              ↑ {line.remark}
            </p>
          )}
        </div>
      ))}
    </div>
  )
}

function Card({ block }: { block: ContentBlockCardBlock }) {
  return (
    <figure className="m-0 flex flex-[0_1_240px] flex-col gap-2">
      {block.caption && <figcaption className="kicker">{block.caption}</figcaption>}
      {/* A scrap of kraft paper with torn edges instead of a boxed card. */}
      <div className="torn -rotate-2 bg-kraft px-5 pt-4 pb-5">
        <div className="mb-1 font-display text-sm font-bold tracking-[0.08em] uppercase">
          {block.title}
        </div>
        <ul lang="pl" className="m-0 list-none p-0 text-lg leading-8">
          {block.items.map((item, i) => (
            <li key={i}>
              <RichText spans={item.content} />
            </li>
          ))}
        </ul>
      </div>
    </figure>
  )
}
