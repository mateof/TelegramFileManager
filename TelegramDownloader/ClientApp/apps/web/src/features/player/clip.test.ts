import { describe, expect, it } from 'vitest';
import { clipDuration, clipOf, continuesInSameFile, hasClip, knownDuration, toFileTime, toTrackRanges, toTrackTime } from './clip';

describe('clip arithmetic', () => {
  it('normalises clips', () => {
    expect(clipOf(undefined)).toEqual({ start: 0 });
    expect(clipOf({ clip: { start: 10, end: null } })).toEqual({ start: 10 });
    expect(clipOf({ clip: { start: -1, end: 20 } })).toEqual({ start: 0, end: 20 });
    expect(clipOf({ clip: { start: 30, end: 20 } })).toEqual({ start: 30 }); // an end before the start is ignored
    expect(hasClip({})).toBe(false);
    expect(hasClip({ clip: { start: 0, end: null } })).toBe(false);
    expect(hasClip({ clip: { start: 0, end: 30 } })).toBe(true);
  });

  it('converts between file and track time', () => {
    const c = { start: 30, end: 60 };
    expect(clipDuration(c, 100)).toBe(30);
    expect(clipDuration({ start: 60 }, 100)).toBe(40);
    expect(clipDuration({ start: 60 }, NaN)).toBeNaN();
    expect(toTrackTime(c, 45, 100)).toBe(15);
    expect(toTrackTime(c, 10, 100)).toBe(0);
    expect(toTrackTime(c, 80, 100)).toBe(30);
    expect(toFileTime(c, 5, 100)).toBe(35);
    expect(toFileTime(c, 500, 100)).toBe(60);
    expect(toFileTime({ start: 60 }, 500, 100)).toBe(100);
  });

  it('knows the duration before loading', () => {
    expect(knownDuration({ clip: { start: 30, end: 75 } })).toBe(45);
    expect(knownDuration({ durationSeconds: 200 })).toBe(200);
    expect(knownDuration({ clip: { start: 50 }, durationSeconds: 200 })).toBe(150);
    expect(knownDuration({ clip: { start: 50 } })).toBeUndefined();
  });

  it('detects contiguous clips of the same file', () => {
    const a = { url: 'u', clip: { start: 0, end: 30 } };
    expect(continuesInSameFile(a, { url: 'u', clip: { start: 30.2 } })).toBe(true);
    expect(continuesInSameFile(a, { url: 'u', clip: { start: 45 } })).toBe(false);
    expect(continuesInSameFile(a, { url: 'v', clip: { start: 30 } })).toBe(false);
    expect(continuesInSameFile({ url: 'u', clip: { start: 60 } }, { url: 'u', clip: { start: 60 } })).toBe(false);
    expect(continuesInSameFile(a, { url: 'u' })).toBe(false);
  });

  it('maps buffered ranges into the clip', () => {
    expect(toTrackRanges({ start: 30, end: 60 }, [{ start: 0, end: 40 }, { start: 55, end: 90 }], 100)).toEqual([
      { start: 0, end: 10 },
      { start: 25, end: 30 }
    ]);
    const whole = [{ start: 0, end: 10 }];
    expect(toTrackRanges({ start: 0 }, whole, 100)).toBe(whole);
  });
});
