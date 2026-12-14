import { describe, expect, it } from 'vitest';
import { isolatedText } from './isolated-text';

// R-W31, G3 T417-02: member text in a plain-text sink is isolated and cannot close the isolate early.

const FSI = '⁨';
const PDI = '⁩';

function count(text: string, character: string): number {
  return text.split(character).length - 1;
}

describe('isolatedText', () => {
  it('wraps a plain name in one isolate', () => {
    expect(isolatedText('Everyday')).toBe(`${FSI}Everyday${PDI}`);
  });

  it('gives an empty name an empty isolate', () => {
    expect(isolatedText('')).toBe(`${FSI}${PDI}`);
  });

  it.each([
    ['U+061C', '؜'],
    ['U+200E', '‎'],
    ['U+200F', '‏'],
    ['U+202A', '‪'],
    ['U+202B', '‫'],
    ['U+202C', '‬'],
    ['U+202D', '‭'],
    ['U+202E', '‮'],
    ['U+2066', '⁦'],
    ['U+2067', '⁧'],
    ['U+2068', '⁨'],
    ['U+2069', '⁩'],
  ])('removes %s from the name', (_label, control) => {
    expect(isolatedText(`a${control}b`)).toBe(`${FSI}ab${PDI}`);
  });

  it('leaves exactly one FSI and one PDI, at the ends, for a name holding U+2069 U+202E', () => {
    const output = isolatedText(`Sav${PDI}‮ings`);
    expect(count(output, FSI)).toBe(1);
    expect(count(output, PDI)).toBe(1);
    expect(output.startsWith(FSI)).toBe(true);
    expect(output.endsWith(PDI)).toBe(true);
    expect(output).toBe(`${FSI}Savings${PDI}`);
  });

  it('keeps ordinary non-ASCII letters and zero-width joiners outside the removed set', () => {
    expect(isolatedText('Café 東京')).toBe(`${FSI}Café 東京${PDI}`);
  });
});
