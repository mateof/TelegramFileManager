import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { ConfirmHost } from '@tfm/ui';
import type { ComponentType } from 'react';
import { describe, expect, it } from 'vitest';
import { refreshChannels, useChannels } from '@/shell/useChannels';
import { channel, channelsServer } from '@/test/channelsServer';
import { CreateChannelDialog, JoinChannelDialog, LeaveChannelDialog } from './ChannelDialogs';

type Server = ReturnType<typeof channelsServer>;
type User = ReturnType<typeof userEvent.setup>;

function Names() {
  const { data } = useChannels();
  return <output data-testid="names">{data?.map((c) => c.name).join(',')}</output>;
}

async function renderDialog(Dialog: ComponentType<{ open: boolean; onOpenChange: (open: boolean) => void }>, server: Server) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <Names />
      <Dialog open onOpenChange={() => {}} />
      <ConfirmHost />
    </QueryClientProvider>
  );
  await waitFor(() => expect(screen.getByTestId('names')).not.toBeEmptyDOMElement());
  server.hold();
  act(() => {
    void refreshChannels(client);
  });
  await waitFor(() => expect(server.listRequests).toHaveLength(2));
  server.held = false;
  return userEvent.setup();
}

const actions: [string, ComponentType<{ open: boolean; onOpenChange: (open: boolean) => void }>, (user: User) => Promise<void>, string][] = [
  [
    'joining',
    JoinChannelDialog,
    async (user) => {
      await user.type(screen.getByLabelText('Invite link'), 'https://t.me/+AbCdEf');
      await user.click(screen.getByRole('button', { name: 'Join' }));
    },
    'Music,Old,Joined'
  ],
  [
    'creating',
    CreateChannelDialog,
    async (user) => {
      await user.type(screen.getByLabelText('Name'), 'Joined');
      await user.click(screen.getByRole('button', { name: 'Create' }));
    },
    'Music,Old,Joined'
  ],
  [
    'leaving',
    LeaveChannelDialog,
    async (user) => {
      await user.click(screen.getByRole('button', { name: 'Pick a channel' }));
      await user.click(screen.getByRole('button', { name: /Old/ }));
      await user.click(screen.getByRole('button', { name: 'Leave' }));
      const confirmation = await screen.findByRole('alertdialog');
      await user.click(within(confirmation).getByRole('button', { name: 'Leave' }));
    },
    'Music'
  ]
];

describe('after changing the channels of the account', () => {
  it.each(actions)('%s cancels the request in flight and shows the resulting list', async (_name, Dialog, run, expected) => {
    const server = channelsServer();
    server.channels = [channel(1, 'Music'), channel(3, 'Old')];
    const user = await renderDialog(Dialog, server);

    await run(user);

    await waitFor(() => expect(screen.getByTestId('names')).toHaveTextContent(expected, { normalizeWhitespace: true }));
    expect(screen.getByTestId('names').textContent).toBe(expected);
    expect(server.listRequests[1].aborted).toBe(true);
    expect(server.listRequests).toHaveLength(3);
  });
});
