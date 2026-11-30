type Props = {
  title: string
  note: string
}

/** A plain message page: "not found" states. Every section now has its own page. */
export function PlaceholderPage({ title, note }: Props) {
  return (
    <main className="mx-auto max-w-[880px] px-4 pt-10 pb-18 md:px-10">
      <h1 className="mt-0 font-display text-4xl leading-tight font-black tracking-tight uppercase">{title}</h1>
      {note && <p className="mt-3 max-w-[600px] text-[17px] leading-relaxed text-muted">{note}</p>}
    </main>
  )
}
