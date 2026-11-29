import { readFileSync, readdirSync, statSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'

const src = join(__dirname, '..')
const read = (p: string) => readFileSync(p, 'utf8')
const walk = (dir: string): string[] =>
  readdirSync(dir).flatMap((f) => {
    const p = join(dir, f)
    return statSync(p).isDirectory() ? walk(p) : [p]
  })

describe('design tokens', () => {
  const tokens = read(join(__dirname, 'tokens.css'))

  it('Tokens_DefineColoursRadiiAndSpacingOnRootAndLightTheme', () => {
    expect(tokens).toMatch(/:root\s*{/)
    expect(tokens).toMatch(/\[data-theme='light'\]\s*{/)
    for (const v of ['--primary', '--surface-container-lowest', '--surface-container-low', '--on-surface', '--radius-md', '--radius-full', '--gutter-lg', '--page-margin', '--section']) {
      expect(tokens).toContain(`${v}:`)
    }
    const light = tokens.slice(tokens.indexOf("[data-theme='light']"))
    expect(light).toContain('--surface-container-lowest: #ffffff')
  })

  it('Styles_NoHexColourLiteralsOutsideTokensCss', () => {
    const offenders = walk(src)
      .filter((f) => /\.(css|tsx?)$/.test(f) && !f.endsWith('tokens.css') && !f.endsWith('tokens.test.ts'))
      .filter((f) => /#[0-9a-fA-F]{3,8}\b/.test(read(f).replace(/&#\d+;/g, '')))
    expect(offenders).toEqual([])
  })

  it('Shell_CssPanelIsToggleableAndSidebarBecomesMenuBelow768', () => {
    const css = read(join(src, 'index.css'))
    expect(css).toMatch(/\.shell__panel:not\(\.shell__panel--open\)\s*{\s*display:\s*none/)
    expect(css).toMatch(/@media \(max-width: 1279px\)[^{]*{[^@]*\.shell__panel--open\s*{[^}]*position:\s*fixed/)
    expect(css).toContain('@media (max-width: 767px)')
    expect(css).toMatch(/\.shell__panel\s*{[^}]*width:\s*320px|grid-template-columns:[^;]*320px/)
  })
})
