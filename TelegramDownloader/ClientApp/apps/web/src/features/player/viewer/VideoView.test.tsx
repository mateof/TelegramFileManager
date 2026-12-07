import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { ViewerItem } from '../public';
import VideoView from './VideoView';

const item = { id: 'v1', name: 'Holiday.mp4', kind: 'video', url: 'http://tfm.test/api/v1/files/v1.mp4' } as ViewerItem;

describe('VideoView', () => {
  /** Whether the element was in the page each time a source was given to it. */
  let connected: boolean[];

  beforeEach(() => {
    connected = [];
    vi.spyOn(HTMLMediaElement.prototype, 'src', 'set').mockImplementation(function (this: HTMLMediaElement) {
      connected.push(this.isConnected);
    });
    vi.spyOn(HTMLMediaElement.prototype, 'canPlayType').mockReturnValue('maybe');
  });
  afterEach(() => vi.restoreAllMocks());

  it('gives the video its source only once it is in the page, so no media event is lost', () => {
    const { container } = render(<VideoView item={item} />);
    // Not rendered as a prop: React would set it on the detached element
    expect(container.querySelector('video')).not.toHaveAttribute('src');
    expect(connected).toEqual([true]);
  });

  it('reads the duration and resumes when the metadata arrives', () => {
    const watched = { ...item, watch: { channelId: 'c', fileId: 'f', startAtSeconds: 42 } } as unknown as ViewerItem;
    const { container } = render(<VideoView item={watched} />);
    const video = container.querySelector('video')!;
    Object.defineProperty(video, 'duration', { value: 252, configurable: true });
    fireEvent.loadedMetadata(video);
    expect(video.currentTime).toBe(42);
    expect(screen.getByText(/4:12/)).toBeInTheDocument();
  });

  it('plays the next episode when the countdown ends, unless cancelled', () => {
    vi.useFakeTimers();
    // A second at a time: each tick is scheduled once the previous one rendered
    const seconds = (n: number) => {
      for (let i = 0; i < n; i++) act(() => vi.advanceTimersByTime(1000));
    };
    try {
      const play = vi.fn();
      const { container, unmount } = render(<VideoView item={item} next={{ name: 'Dark · S01E02', play }} />);
      const video = container.querySelector('video')!;
      fireEvent.ended(video);
      expect(screen.getByText('Dark · S01E02')).toBeInTheDocument();
      seconds(9);
      expect(play).not.toHaveBeenCalled();
      expect(screen.getByText('Next episode in 1 s')).toBeInTheDocument();
      seconds(1);
      expect(play).toHaveBeenCalledTimes(1);
      // The viewer shows the next episode instead
      unmount();

      // Cancelled: nothing plays
      const other = vi.fn();
      const second = render(<VideoView item={{ ...item, id: 'v2' }} next={{ name: 'Dark · S01E03', play: other }} />);
      fireEvent.ended(second.container.querySelector('video')!);
      fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
      seconds(15);
      expect(other).not.toHaveBeenCalled();
      expect(screen.queryByText('Dark · S01E03')).not.toBeInTheDocument();
    } finally {
      vi.useRealTimers();
    }
  });

  it('offers nothing at the end without a next episode', () => {
    const { container } = render(<VideoView item={item} />);
    fireEvent.ended(container.querySelector('video')!);
    expect(screen.queryByRole('button', { name: 'Play now' })).not.toBeInTheDocument();
  });
});
