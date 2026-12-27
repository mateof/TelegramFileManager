import { useCallback, useEffect, useRef, type RefCallback, type RefObject } from 'react';

export type SwipeDirection = 'left' | 'right' | 'down';

/** Movement (px) before deciding what a gesture is. */
const LOCK_DISTANCE = 10;
/** Horizontal movement (px) of a page swipe. */
const PAGE_SWIPE_DISTANCE = 56;
/** A panel closes when dragged this far (share of its size, or px)... */
const CLOSE_RATIO = 0.35;
const CLOSE_DISTANCE = 160;
/** ...or flicked this fast (px/ms). */
const FLICK_SPEED = 0.5;
const SETTLE_MS = 180;

const OWNERS = 'input, textarea, select, [contenteditable="true"], [role="slider"], [data-no-swipe]';

/**
 * Whether a touch that starts at `target` belongs to something inside `root`:
 * a field, a slider, a drag handle (`touch-action: none`), content that scrolls
 * sideways (`x`) or a list that is not at its top (`down`).
 */
function isTaken(target: EventTarget | null, root: HTMLElement, axis: 'x' | 'down'): boolean {
  for (let el = target instanceof Element ? target : null; el && el !== root; el = el.parentElement) {
    if (el.matches(OWNERS)) return true;
    const style = getComputedStyle(el);
    if (style.touchAction === 'none') return true;
    if (axis === 'x' && /auto|scroll/.test(style.overflowX) && el.scrollWidth > el.clientWidth + 1) return true;
    if (axis === 'down' && /auto|scroll/.test(style.overflowY) && el.scrollTop > 0) return true;
  }
  return false;
}

/** The panel follows the finger towards `direction`, and closes when released far or fast enough. */
function attachSwipeDismiss(el: HTMLElement, direction: SwipeDirection, onDismiss: () => void): () => void {
  const vertical = direction === 'down';
  const sign = direction === 'left' ? -1 : 1;
  let start: { x: number; y: number } | null = null;
  let dragging = false;
  let closing = false;
  let offset = 0;
  let speed = 0;
  let lastMove = 0;

  // `translate` and not `transform`: the opening animation of the panels uses the latter
  const moveTo = (px: number) => {
    el.style.translate = px === 0 ? '' : vertical ? `0 ${px}px` : `${px * sign}px 0`;
  };
  const settle = () => {
    el.style.transition = `translate ${SETTLE_MS}ms ease-out`;
    moveTo(0);
  };
  const cancel = () => {
    if (dragging && !closing) settle();
    start = null;
    dragging = false;
  };

  const onStart = (e: TouchEvent) => {
    if (closing) return;
    cancel();
    if (e.touches.length !== 1 || isTaken(e.target, el, vertical ? 'down' : 'x')) return;
    start = { x: e.touches[0].clientX, y: e.touches[0].clientY };
    offset = 0;
    speed = 0;
    lastMove = e.timeStamp;
  };
  const onMove = (e: TouchEvent) => {
    if (!start || closing) return;
    if (e.touches.length !== 1) return cancel();
    const dx = e.touches[0].clientX - start.x;
    const dy = e.touches[0].clientY - start.y;
    const along = (vertical ? dy : dx) * sign;
    if (!dragging) {
      if (Math.max(Math.abs(dx), Math.abs(dy)) < LOCK_DISTANCE) return;
      if (along <= Math.abs(vertical ? dx : dy)) {
        // A scroll, or a swipe the other way
        start = null;
        return;
      }
      dragging = true;
      el.style.transition = 'none';
    }
    if (e.cancelable) e.preventDefault();
    const next = Math.max(0, along);
    speed = (next - offset) / Math.max(1, e.timeStamp - lastMove);
    offset = next;
    lastMove = e.timeStamp;
    moveTo(offset);
  };
  const onEnd = (e: TouchEvent) => {
    if (!dragging || closing) {
      start = null;
      return;
    }
    const size = vertical ? el.offsetHeight : el.offsetWidth;
    // A finger that stopped before leaving is not a flick
    const flick = speed > FLICK_SPEED && e.timeStamp - lastMove < 100;
    if (!flick && offset < Math.min(size * CLOSE_RATIO, CLOSE_DISTANCE)) return cancel();
    closing = true;
    start = null;
    el.style.transition = `translate ${SETTLE_MS}ms ease-out`;
    moveTo(size);
    setTimeout(() => {
      // Already out of the screen: no closing animation from the start position
      el.style.animation = 'none';
      onDismiss();
    }, SETTLE_MS);
  };

  el.addEventListener('touchstart', onStart, { passive: true });
  el.addEventListener('touchmove', onMove, { passive: false });
  el.addEventListener('touchend', onEnd);
  el.addEventListener('touchcancel', cancel);
  return () => {
    el.removeEventListener('touchstart', onStart);
    el.removeEventListener('touchmove', onMove);
    el.removeEventListener('touchend', onEnd);
    el.removeEventListener('touchcancel', cancel);
  };
}

/** Ref for a panel that closes by dragging it with the finger. Always keep a button that closes it too. */
export function useSwipeDismiss<T extends HTMLElement>(direction: SwipeDirection | null, onDismiss: () => void): RefCallback<T> {
  const latest = useRef(onDismiss);
  useEffect(() => {
    latest.current = onDismiss;
  });
  return useCallback((el: T | null) => (el && direction ? attachSwipeDismiss(el, direction, () => latest.current()) : undefined), [direction]);
}

/**
 * Horizontal swipes anywhere inside an element (not only from the edge of the
 * screen, where phones have their own "back" gesture). Dialogs and drawers are
 * portals, so their touches do not get here.
 */
export function useSwipe(ref: RefObject<HTMLElement | null>, onSwipe: (direction: 'left' | 'right') => void, enabled = true): void {
  const latest = useRef(onSwipe);
  useEffect(() => {
    latest.current = onSwipe;
  });
  useEffect(() => {
    const el = ref.current;
    if (!el || !enabled) return;
    let start: { x: number; y: number } | null = null;
    let done = false;
    const onStart = (e: TouchEvent) => {
      done = false;
      start = e.touches.length === 1 && !isTaken(e.target, el, 'x') ? { x: e.touches[0].clientX, y: e.touches[0].clientY } : null;
    };
    const onMove = (e: TouchEvent) => {
      if (!start) return;
      const dx = e.touches[0].clientX - start.x;
      const dy = e.touches[0].clientY - start.y;
      if (Math.max(Math.abs(dx), Math.abs(dy)) < LOCK_DISTANCE) return;
      if (e.touches.length !== 1 || Math.abs(dx) < Math.abs(dy) * 1.5) {
        start = null;
        return;
      }
      // Ours: without this the browser takes it as "back" / "forward" in its history
      if (e.cancelable) e.preventDefault();
      if (done || Math.abs(dx) < PAGE_SWIPE_DISTANCE) return;
      done = true;
      latest.current(dx < 0 ? 'left' : 'right');
    };
    const onEnd = () => {
      start = null;
    };
    el.addEventListener('touchstart', onStart, { passive: true });
    el.addEventListener('touchmove', onMove, { passive: false });
    el.addEventListener('touchend', onEnd);
    el.addEventListener('touchcancel', onEnd);
    return () => {
      el.removeEventListener('touchstart', onStart);
      el.removeEventListener('touchmove', onMove);
      el.removeEventListener('touchend', onEnd);
      el.removeEventListener('touchcancel', onEnd);
    };
  }, [ref, enabled]);
}
