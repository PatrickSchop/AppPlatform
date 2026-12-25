import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative, resolve } from 'node:path';
import { describe, expect, it } from 'vitest';

/** A colour value: hex, rgb()/hsl(), or the names white and black ("white-space" is not a colour). */
const COLOUR = /#[0-9a-f]{3,8}\b|\b(?:rgb|hsl)a?\(|\b(?:white|black)\b(?!-)/i;

const root = resolve(process.cwd(), 'src');

function sources(dir: string): string[] {
  return readdirSync(dir).flatMap(name => {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) return sources(path);
    return /\.(ts|html|scss)$/.test(name) && !/\.spec\.ts$/.test(name) ? [path] : [];
  });
}

describe('design tokens', () => {
  it('recognises colour values', () => {
    for (const text of ['color: #333', 'background: white', 'rgba(0, 0, 0, 0.5)', 'HSL(1 2% 3%)']) {
      expect(text).toMatch(COLOUR);
    }
    for (const text of ['white-space: nowrap', 'var(--color-text)', '#panel']) {
      expect(text).not.toMatch(COLOUR);
    }
  });

  it('are the only colours in the app: components use var(--color-*)', () => {
    const files = sources(root);
    expect(files.length).toBeGreaterThan(20);

    const hits = files.flatMap(file =>
      readFileSync(file, 'utf8').split('\n').flatMap((line, i) =>
        COLOUR.test(line) ? [`${relative(root, file)}:${i + 1}: ${line.trim()}`] : []));
    expect(hits).toEqual([]);
  });
});
