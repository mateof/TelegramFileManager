import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useUi } from '@/stores/ui';
import { AppearanceSection } from './AppearanceSection';

const select = () => screen.getByRole('combobox', { name: 'Refresh the channel list automatically' });

const renderSection = () =>
  render(
    <MemoryRouter>
      <AppearanceSection />
    </MemoryRouter>
  );

beforeEach(() => {
  localStorage.removeItem('tfm.web.ui');
  useUi.setState({ channelRefreshMinutes: 60 });
});

describe('channel refresh interval in Appearance', () => {
  it('starts at one hour', () => {
    renderSection();
    expect(select()).toHaveTextContent('1 hour');
  });

  it('offers from never to six hours', async () => {
    const user = userEvent.setup();
    renderSection();
    await user.click(select());
    expect(screen.getAllByRole('option').map((o) => o.textContent)).toEqual(['Never', '15 minutes', '30 minutes', '1 hour', '3 hours', '6 hours']);
  });

  it.each([
    ['Never', 0],
    ['3 hours', 180]
  ])('keeps "%s" after reloading the page', async (label, minutes) => {
    const user = userEvent.setup();
    renderSection();
    await user.click(select());
    await user.click(screen.getByRole('option', { name: label }));
    expect(select()).toHaveTextContent(label);

    vi.resetModules();
    const reloaded = await import('@/stores/ui');
    expect(reloaded.useUi.getState().channelRefreshMinutes).toBe(minutes);
  });
});
