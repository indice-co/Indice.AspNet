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

  it('decodes hex escapes, consuming one whitespace terminator', () => {
    expect(parseCssString('"\\41 va"')).toBe('Ava');
    expect(parseCssString('"\\000041va"')).toBe('Ava');
    expect(parseCssString('"\\41\r\nva"')).toBe('Ava');
    expect(parseCssString('"\\3a9 mega"')).toBe('Ωmega');
    expect(parseCssString('"\\1F916  Bot"')).toBe('\u{1F916} Bot');
  });

  it('drops line continuations', () => {
    expect(parseCssString('"Al\\\nex"')).toBe('Alex');
    expect(parseCssString('"Al\\\r\nex"')).toBe('Alex');
  });

  it('replaces zero, surrogate and out-of-range code points with U+FFFD', () => {
    expect(parseCssString('"\\0"')).toBe('\uFFFD');
    expect(parseCssString('"\\D800x"')).toBe('\uFFFDx');
    expect(parseCssString('"\\110000"')).toBe('\uFFFD');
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
