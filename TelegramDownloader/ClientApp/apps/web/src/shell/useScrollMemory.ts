import { useLayoutEffect, useRef } from 'react';
import { useLocation, useNavigationType } from 'react-router';

const RESTORE_LIMIT_MS = 15_000;
const USER_SCROLL_EVENTS = ['wheel', 'touchstart', 'pointerdown', 'keydown'] as const;

export function useScrollMemory<T extends HTMLElement>() {
  const scroller = useRef<T>(null);
  const { key, pathname } = useLocation();
  const action = useNavigationType();
  const positions = useRef(new Map<string, number>());
  const current = useRef({ key, pathname });
  const restoring = useRef(false);

  useLayoutEffect(() => {
    const el = scroller.current;
    if (!el) return;
    const remember = () => {
      if (!restoring.current) positions.current.set(current.current.key, el.scrollTop);
    };
    el.addEventListener('scroll', remember, { passive: true });
    return () => el.removeEventListener('scroll', remember);
  }, []);

  useLayoutEffect(() => {
    const el = scroller.current;
    const previous = current.current;
    current.current = { key, pathname };
    if (!el || previous.key === key) return;

    const saved = action === 'POP' ? positions.current.get(key) : undefined;
    if (saved === undefined) {
      if (previous.pathname !== pathname) el.scrollTop = 0;
      positions.current.set(key, el.scrollTop);
      return;
    }

    let frame = 0;
    const deadline = performance.now() + RESTORE_LIMIT_MS;
    const stop = () => {
      restoring.current = false;
      cancelAnimationFrame(frame);
      for (const type of USER_SCROLL_EVENTS) window.removeEventListener(type, stop, true);
    };
    const restore = () => {
      el.scrollTop = saved;
      if (Math.abs(el.scrollTop - saved) <= 1 || performance.now() > deadline) stop();
      else frame = requestAnimationFrame(restore);
    };
    restoring.current = true;
    for (const type of USER_SCROLL_EVENTS) window.addEventListener(type, stop, { capture: true, passive: true });
    restore();
    return stop;
  }, [action, key, pathname]);

  return scroller;
}
