import { describe, it, expect } from 'vitest';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

const css = readFileSync(resolve(process.cwd(), 'styles/platform.css'), 'utf8');

/** The body of the first block whose selector line contains `selector`. */
function block(selector: string): string {
  const start = css.indexOf(selector);
  expect(start, `selector ${selector}`).toBeGreaterThanOrEqual(0);
  const open = css.indexOf('{', start);
  let depth = 0;
  for (let i = open; i < css.length; i++) {
    if (css[i] === '{') depth++;
    if (css[i] === '}' && --depth === 0) return css.slice(open + 1, i);
  }
  throw new Error('unbalanced');
}

const themed = [
  '--color-bg', '--color-surface', '--color-text', '--color-text-muted', '--color-border',
  '--color-primary-hover', '--color-primary-text', '--color-danger', '--color-on-danger',
  '--color-danger-hover', '--color-success-bg', '--color-success-text', '--color-warning-bg',
  '--color-warning-text', '--color-info-bg', '--color-info-text', '--color-focus', '--color-backdrop',
];

describe('platform.css', () => {
  it.each([
    [":root[data-theme='light']"],
    [":root:not([data-theme='light'])"],
    [":root[data-theme='dark'] {"],
  ])('defines every themed token in %s', selector => {
    const body = block(selector);
    for (const token of themed) expect(body, token).toContain(`${token}:`);
  });

  it('uses no colour literal outside the token blocks', () => {
    const afterTokens = css.slice(css.indexOf('/* ---------- Base ---------- */'));
    expect(afterTokens).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
  });
});
