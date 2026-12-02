import { t } from '../../i18n/index.ts'

const repoUrl = 'https://github.com/JustDimcore/PolishLearningPortal'
const sectionNumber = (n: number) => String(n).padStart(2, '0')

/** What the site stores, in plain words. */
export function PrivacyPage() {
  const sections = t.privacy.sections
  const last = sections.length - 1

  return (
    <main className="mx-auto flex max-w-[880px] flex-col gap-12 px-4 pt-10 pb-18 md:px-10">
      <header>
        <div className="kicker">{t.privacy.kicker}</div>
        <h1 className="mt-2 mb-0 font-display text-4xl leading-tight font-black tracking-tight uppercase">{t.privacy.title}</h1>
        <p className="mt-3 mb-0 max-w-[600px] text-[17px] leading-relaxed text-muted">{t.privacy.intro}</p>
      </header>

      {sections.map((section, index) => (
        <section key={section.title} aria-labelledby={`privacy-${index}`}>
          <h2 id={`privacy-${index}`} className="m-0 flex items-baseline gap-3 font-display text-[22px] font-black uppercase">
            <span className="text-vermilion-dark">{sectionNumber(index + 1)}</span>
            <span>{section.title}</span>
          </h2>
          <p className="mt-3 mb-0 max-w-[640px] text-[17px] leading-relaxed">
            {section.text}
            {index === last && (
              <>
                {' '}
                <a href={repoUrl}>{t.privacy.repoLabel}</a>
              </>
            )}
          </p>
        </section>
      ))}
    </main>
  )
}
