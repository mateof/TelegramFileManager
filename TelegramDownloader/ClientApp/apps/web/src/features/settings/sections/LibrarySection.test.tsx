import type { ApiLibraryScanStateDto, AppConfigDto } from '@tfm/api-client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ConfirmHost } from '@tfm/ui';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { api } from '@/lib/api';
import { sampleConfig } from '../model/fixtures';
import { useSettingsDraft } from '../model/useSettingsForm';
import SettingsPage from '../pages/SettingsPage';

const rules = [
  { channelId: 1, path: '/Cine/', kind: 'movie' },
  { channelId: 1, path: '/Series/', kind: 'series' },
  { channelId: 2, path: '/', kind: 'ignore' }
] as AppConfigDto['libraryFolderRules'];

let scan: ReturnType<typeof vi.spyOn>;
let update: ReturnType<typeof vi.spyOn>;
let state: ApiLibraryScanStateDto | null;

beforeEach(() => {
  state = null;
  vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(JSON.stringify({ success: false, data: null, error: { code: 'not_found', message: '' } }), { status: 404 }));
  vi.spyOn(api.config, 'get').mockImplementation(async () => sampleConfig({ libraryEnabled: true, libraryFolderRules: rules }));
  update = vi.spyOn(api.config, 'update').mockImplementation(async () => sampleConfig({ libraryEnabled: true, libraryFolderRules: rules })) as never;
  vi.spyOn(api.library, 'scanState').mockImplementation(async () => state);
  scan = vi.spyOn(api.library, 'scan').mockResolvedValue(undefined as never) as never;
});

afterEach(() => {
  useSettingsDraft.getState().reset();
  vi.restoreAllMocks();
});

async function show(first = '/Cine/') {
  const router = createMemoryRouter([{ path: '/settings/:section', element: <SettingsPage /> }], { initialEntries: ['/settings/library'] });
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RouterProvider router={router} />
      <ConfirmHost />
    </QueryClientProvider>
  );
  await screen.findByText(first);
  return userEvent.setup();
}

describe('scan of folder rules', { timeout: 30_000 }, () => {
  it('scans one rule', async () => {
    const user = await show();
    await user.click(screen.getAllByRole('button', { name: 'Scan this folder' })[1]!);
    await waitFor(() => expect(scan).toHaveBeenCalledWith({ folders: [{ channelId: 1, path: '/Series/' }], force: false }));
    expect(update).not.toHaveBeenCalled();
  });

  it('scans the selected rules, also in full', async () => {
    const user = await show();
    await user.click(screen.getByRole('checkbox', { name: 'Select Channel 1 /Cine/' }));
    await user.click(screen.getByRole('checkbox', { name: 'Select Channel 2 /' }));
    expect(screen.getByText('2 folders selected')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Scan the selected' }));
    const folders = [
      { channelId: 1, path: '/Cine/' },
      { channelId: 2, path: '/' }
    ];
    await waitFor(() => expect(scan).toHaveBeenLastCalledWith({ folders, force: false }));
    await user.click(screen.getAllByRole('button', { name: 'Full rescan' })[0]!);
    await waitFor(() => expect(scan).toHaveBeenLastCalledWith({ folders, force: true }));
    // A rule that is removed is not scanned
    await user.click(screen.getAllByRole('button', { name: 'Remove' })[0]!);
    expect(screen.getByText('1 folder selected')).toBeInTheDocument();
  });

  it('saves the changes before scanning', async () => {
    const user = await show();
    await user.click(screen.getAllByRole('button', { name: 'Remove' })[0]!);
    await user.click(screen.getAllByRole('button', { name: 'Save & scan this folder' })[0]!);
    await waitFor(() => expect(scan).toHaveBeenCalledWith({ folders: [{ channelId: 1, path: '/Series/' }], force: false }));
    expect(update.mock.invocationCallOrder[0]!).toBeLessThan(scan.mock.invocationCallOrder[0]!);
  });

  it('waits for the running scan and says what it covers', async () => {
    state = { running: true, channelsTotal: 1, channelsScanned: 0, filesSeen: 0, scope: '1', folders: [{ channelId: 1, path: '/Cine/' }] } as ApiLibraryScanStateDto;
    await show();
    expect(await screen.findByText('A scan is running. Its progress is below.')).toBeInTheDocument();
    expect(screen.getByText('Only: Channel 1 /Cine/')).toBeInTheDocument();
    for (const button of screen.getAllByRole('button', { name: 'Scan this folder' })) expect(button).toBeDisabled();
  });
});

describe('name cleanup', { timeout: 30_000 }, () => {
  const result = { cleaned: 'Atlantis1', steps: [{ rule: 'addresses', result: 'Atlantis1M1080' }, { rule: 'glued-quality', result: 'Atlantis1' }], errors: [], title: 'Atlantis1', isSeries: false, source: 'file' };

  it('tries the name with the rules being edited and shows what it looks for', async () => {
    const test = vi.spyOn(api.library, 'testNameCleanup').mockResolvedValue(result);
    await show();
    expect(await screen.findByText('Cut at a quality glued to the title:')).toBeInTheDocument();
    expect(screen.getByText('Web addresses (always):')).toBeInTheDocument();
    expect(test).toHaveBeenCalledWith(
      { name: 'Atlantis1M1080.www.newpct.com.mkv', folderPath: null, presets: ['websites', 'channel-prefix', 'mentions', 'glued-quality', 'brackets'], rules: [] },
      expect.anything()
    );
  });

  it('saves the built-in rules and the own ones', async () => {
    vi.spyOn(api.library, 'testNameCleanup').mockResolvedValue(result);
    const user = await show();
    await user.click(screen.getByRole('checkbox', { name: /Cut from the first parenthesis/ }));
    await user.click(screen.getByRole('checkbox', { name: /Remove mentions and hashtags/ }));
    await user.click(screen.getAllByRole('button', { name: 'Add rule' }).at(-1)!);
    await user.type(screen.getByRole('textbox', { name: 'Pattern of rule 1' }), 'M\\d{{3,4}.*');
    await user.click(screen.getAllByRole('button', { name: 'Save & scan' })[0]!);
    await waitFor(() =>
      expect(update).toHaveBeenCalledWith(
        expect.objectContaining({
          libraryCleanupPresets: ['websites', 'channel-prefix', 'cut-parenthesis', 'glued-quality', 'brackets'],
          libraryCleanupRules: [{ pattern: 'M\\d{3,4}.*', mode: 'remove', replacement: '', enabled: true }]
        })
      )
    );
    await waitFor(() => expect(scan).toHaveBeenCalledWith({ force: false }));
  });

  it('does not save a rule without a pattern', async () => {
    vi.spyOn(api.library, 'testNameCleanup').mockResolvedValue(result);
    const user = await show();
    await user.click(screen.getAllByRole('button', { name: 'Add rule' }).at(-1)!);
    expect(await screen.findByText('Every rule needs a regular expression')).toBeInTheDocument();
  });
});

describe('rules of a topic', { timeout: 30_000 }, () => {
  it('shows the topic a rule is for', async () => {
    vi.mocked(api.config.get).mockImplementation(async () =>
      sampleConfig({ libraryEnabled: true, libraryFolderRules: [...rules, { channelId: 1, path: '/', topicId: 7, kind: 'series' }] })
    );
    vi.spyOn(api.channels, 'topics').mockResolvedValue([{ id: 7, title: 'Series', color: '#ff93b2', lastMessageDate: new Date().toISOString(), isPinned: false, isClosed: false }]);
    await show();
    expect(await screen.findByText('Topic: Series')).toBeInTheDocument();
  });

  it('searches the rules and pages them', async () => {
    const many = Array.from({ length: 12 }, (_, i) => ({ channelId: 1, path: `/Carpeta ${String(i + 1).padStart(2, '0')}/`, kind: 'movie' }));
    vi.mocked(api.config.get).mockImplementation(async () => sampleConfig({ libraryEnabled: true, libraryFolderRules: many }));
    const user = await show('/Carpeta 01/');
    expect(screen.queryByText('/Carpeta 11/')).not.toBeInTheDocument();
    expect(screen.getByText('Page 1 of 2')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Next page' }));
    expect(screen.getByText('/Carpeta 11/')).toBeInTheDocument();

    await user.type(screen.getByRole('searchbox', { name: 'Search rules' }), 'carpeta 03');
    expect(screen.getByText('/Carpeta 03/')).toBeInTheDocument();
    expect(screen.queryByText('/Carpeta 11/')).not.toBeInTheDocument();
    expect(screen.getByText('1 of 12 rules')).toBeInTheDocument();
  });
});
