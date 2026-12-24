import { describe, it, expect } from 'vitest';
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { join, resolve } from 'node:path';

const css = readFileSync(resolve(process.cwd(), '../app-client/styles/platform.css'), 'utf8');

function sources(dir: string): string[] {
  return readdirSync(dir).flatMap(name => {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) return sources(path);
    return path.endsWith('.ts') && !path.endsWith('.spec.ts') ? [path] : [];
  });
}

describe('ps-* class hooks', () => {
  it('every ps-* class in a component template is styled in platform.css', () => {
    const used = new Set<string>();
    for (const file of sources(resolve(process.cwd(), 'src/lib'))) {
      for (const m of readFileSync(file, 'utf8').matchAll(/class="([^"]+)"/g)) {
        for (const cls of m[1].split(/\s+/)) if (cls.startsWith('ps-') && !cls.includes('{')) used.add(cls);
      }
    }
    expect(used.size).toBeGreaterThan(0);
    const missing = [...used].filter(cls => !css.includes(`.${cls}`));
    expect(missing).toEqual([]);
    expect(css).toContain('.ps-toast-info');
    expect(css).toContain('.ps-toast-error');
    expect(css).toContain('.ps-toast-warning');
  });
});
