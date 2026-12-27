import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { useRef } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { useSwipe, useSwipeDismiss } from './swipe';

type Point = [x: number, y: number];

/** A finger going through some points. */
function drag(el: Element, ...points: Point[]) {
  const touches = ([clientX, clientY]: Point) => ({ touches: [{ clientX, clientY }] as unknown as Touch[] });
  fireEvent.touchStart(el, touches(points[0]));
  for (const p of points.slice(1)) fireEvent.touchMove(el, touches(p));
  fireEvent.touchEnd(el, { touches: [] });
}

function Page({ onSwipe }: { onSwipe: (d: 'left' | 'right') => void }) {
  const ref = useRef<HTMLDivElement>(null);
  useSwipe(ref, onSwipe);
  return (
    <div ref={ref}>
      <p>content</p>
      <input aria-label="field" />
      <div role="slider" aria-label="seek" aria-valuenow={0} tabIndex={0} />
      <div data-testid="wide" style={{ overflowX: 'auto' }}>
        <span>table</span>
      </div>
    </div>
  );
}

describe('useSwipe', () => {
  it('tells left from right, once per gesture', () => {
    const onSwipe = vi.fn();
    render(<Page onSwipe={onSwipe} />);
    drag(screen.getByText('content'), [300, 100], [270, 102], [220, 104], [100, 104]);
    expect(onSwipe.mock.calls).toEqual([['left']]);
    drag(screen.getByText('content'), [100, 100], [130, 100], [180, 100]);
    expect(onSwipe).toHaveBeenLastCalledWith('right');
  });

  it('leaves scrolling, short moves, fields, sliders and sideways scrollers alone', () => {
    const onSwipe = vi.fn();
    render(<Page onSwipe={onSwipe} />);
    drag(screen.getByText('content'), [300, 100], [290, 160], [100, 170]);
    drag(screen.getByText('content'), [300, 100], [270, 100]);
    drag(screen.getByLabelText('field'), [300, 100], [100, 100]);
    drag(screen.getByLabelText('seek'), [300, 100], [100, 100]);
    Object.defineProperty(screen.getByTestId('wide'), 'scrollWidth', { value: 900 });
    drag(screen.getByText('table'), [300, 100], [100, 100]);
    expect(onSwipe).not.toHaveBeenCalled();
  });
});

function Panel({ onDismiss }: { onDismiss: () => void }) {
  const ref = useSwipeDismiss<HTMLDivElement>('down', onDismiss);
  return (
    <div ref={ref} data-testid="panel">
      <p>cover</p>
      <div data-testid="list" style={{ overflowY: 'auto' }}>
        <span>song</span>
      </div>
    </div>
  );
}

describe('useSwipeDismiss', () => {
  it('follows the finger and closes when dragged far enough', async () => {
    const onDismiss = vi.fn();
    render(<Panel onDismiss={onDismiss} />);
    const panel = screen.getByTestId('panel');
    Object.defineProperty(panel, 'offsetHeight', { value: 800 });
    fireEvent.touchStart(panel, { touches: [{ clientX: 50, clientY: 100 }] });
    fireEvent.touchMove(panel, { touches: [{ clientX: 50, clientY: 300 }] });
    expect(panel.style.getPropertyValue('translate') || (panel.style as unknown as { translate: string }).translate).toBe('0 200px');
    fireEvent.touchEnd(panel, { touches: [] });
    await waitFor(() => expect(onDismiss).toHaveBeenCalledTimes(1));
  });

  it('does not close on the other directions nor inside a list scrolled down', async () => {
    const onDismiss = vi.fn();
    render(<Panel onDismiss={onDismiss} />);
    drag(screen.getByText('cover'), [50, 400], [50, 100]);
    drag(screen.getByText('cover'), [50, 100], [300, 120]);
    screen.getByTestId('list').scrollTop = 40;
    drag(screen.getByText('song'), [50, 100], [50, 400]);
    await new Promise((r) => setTimeout(r, 250));
    expect(onDismiss).not.toHaveBeenCalled();
  });
});
