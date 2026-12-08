import { parseCssFlag, parseCssString } from './settings';

describe('parseCssString', () => {
  it('unquotes a CSS string, as getPropertyValue returns it', () => {
    expect(parseCssString(' "Ava"')).toBe('Ava');
    expect(parseCssString("'Kosmo Assistant'")).toBe('Kosmo Assistant');
  });

  it('resolves escapes and collapses whitespace', () => {
    expect(parseCssString('"Ava \\"the\\" helper"')).toBe('Ava "the" helper');
    expect(parseCssString('"  Ava \n  Bot "')).toBe('Ava Bot');
  });

  it('accepts an unquoted value and returns empty for an unset property', () => {
    expect(parseCssString('Ava')).toBe('Ava');
    expect(parseCssString('')).toBe('');
    expect(parseCssString('""')).toBe('');
  });
});

describe('parseCssFlag', () => {
  it('is on for true or 1, quoted or not', () => {
    expect(parseCssFlag(' true')).toBeTrue();
    expect(parseCssFlag('TRUE')).toBeTrue();
    expect(parseCssFlag('1')).toBeTrue();
    expect(parseCssFlag('"true"')).toBeTrue();
  });

  it('is off when unset or anything else', () => {
    expect(parseCssFlag('')).toBeFalse();
    expect(parseCssFlag('false')).toBeFalse();
    expect(parseCssFlag('0')).toBeFalse();
    expect(parseCssFlag('yes please')).toBeFalse();
  });
});
