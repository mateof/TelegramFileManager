import { act, fireEvent, render } from '@testing-library/react';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { afterEach, describe, expect, it } from 'vitest';
import { useScrollMemory } from './useScrollMemory';

const VIEWPORT = 500;
let contentHeight = 5000;

function Layout() {
  const main = useScrollMemory<HTMLElement>();
  return (
    <main ref={main}>
      <Outlet />
    </main>
  );
}

function setup() {
  const router = createMemoryRouter([
    {
      element: <Layout />,
      children: [
        { path: '/list', element: <p>list</p> },
        { path: '/item', element: <p>item</p> }
      ]
    }
  ], { initialEntries: ['/list'] });
  const { container } = render(<RouterProvider router={router} />);
  const main = container.querySelector('main')!;
  let top = 0;
  Object.defineProperty(main, 'scrollTop', {
    configurable: true,
    get: () => Math.min(top, contentHeight - VIEWPORT),
    set: (value: number) => {
      top = Math.max(0, Math.min(value, contentHeight - VIEWPORT));
    }
  });
  const scrollTo = (value: number) => {
    main.scrollTop = value;
    fireEvent.scroll(main);
  };
  const go = (to: string | number, options?: { replace?: boolean }) =>
    act(async () => {
      await (typeof to === 'number' ? router.navigate(to) : router.navigate(to, options));
    });
  const frames = () => act(() => new Promise<void>((resolve) => setTimeout(resolve, 80)));
  return { main, scrollTo, go, frames };
}

afterEach(() => {
  contentHeight = 5000;
});

describe('useScrollMemory', () => {
  it('returns to the same position when going back', async () => {
    const { main, scrollTo, go } = setup();
    scrollTo(1800);
    await go('/item');
    expect(main.scrollTop).toBe(0);
    scrollTo(300);
    await go(-1);
    expect(main.scrollTop).toBe(1800);
    await go(1);
    expect(main.scrollTop).toBe(300);
  });

  it('waits for the content to be tall enough to reach the position', async () => {
    const { main, scrollTo, go, frames } = setup();
    scrollTo(1800);
    await go('/item');
    contentHeight = 900;
    await go(-1);
    fireEvent.scroll(main);
    expect(main.scrollTop).toBe(400);
    contentHeight = 5000;
    await frames();
    expect(main.scrollTop).toBe(1800);
  });

  it('stops moving the page as soon as the user scrolls', async () => {
    const { main, scrollTo, go, frames } = setup();
    scrollTo(1800);
    await go('/item');
    contentHeight = 900;
    await go(-1);
    fireEvent.wheel(main);
    scrollTo(100);
    contentHeight = 5000;
    await frames();
    expect(main.scrollTop).toBe(100);
  });

  it('keeps the position of a page whose filters changed the address', async () => {
    const { main, scrollTo, go } = setup();
    scrollTo(1800);
    await go('/list?genre=Drama', { replace: true });
    expect(main.scrollTop).toBe(1800);
    await go('/item');
    await go(-1);
    expect(main.scrollTop).toBe(1800);
  });

  it('opens a page from a link at the top, also one already visited', async () => {
    const { main, scrollTo, go } = setup();
    scrollTo(1800);
    await go('/item');
    await go('/list');
    expect(main.scrollTop).toBe(0);
  });
});
