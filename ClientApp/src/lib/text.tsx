import type { ReactNode } from 'react'

function inline(line: string, key: number): ReactNode {
  const parts = line.split('**')
  return (
    <span key={key}>
      {parts.map((p, i) => (i % 2 === 1 && i < parts.length - 1 ? <strong key={i}>{p}</strong> : p))}
    </span>
  )
}

/** Renders admin-entered text: blank line = paragraph, "- " = bullet list, **bold**. Same rules as the e-mail formatter. */
export function FormattedText({ text }: { text: string }) {
  const blocks = text.replace(/\r\n/g, '\n').split(/\n\n+/).filter((b) => b.trim())
  return (
    <div className="formatted">
      {blocks.map((block, i) => {
        const lines = block.split('\n').filter((l) => l.trim())
        if (lines.every((l) => l.trimStart().startsWith('- ')))
          return (
            <ul key={i}>
              {lines.map((l, j) => (
                <li key={j}>{inline(l.trimStart().slice(2), j)}</li>
              ))}
            </ul>
          )
        return (
          <p key={i}>
            {lines.map((l, j) => (
              <span key={j}>
                {j > 0 && <br />}
                {inline(l.trim(), j)}
              </span>
            ))}
          </p>
        )
      })}
    </div>
  )
}
