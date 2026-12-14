import type { WebAuthStatusDto } from '@tfm/api-client';
import type { QueryClient } from '@tanstack/react-query';
import { create } from 'zustand';
import { queryKeys } from '@/lib/queryKeys';
import { stopRealtime } from '@/lib/realtime';

/** "Remember this profile on this device": the next time the app opens it goes straight in. */
const REMEMBER_KEY = 'tfm.profile.remember';
/** A profile was chosen in this tab: reloading it does not ask again. */
const CHOSEN_KEY = 'tfm.profile.chosen';

function read(storage: () => Storage, key: string): boolean {
  try {
    return storage().getItem(key) === '1';
  } catch {
    return false;
  }
}

function write(storage: () => Storage, key: string, on: boolean) {
  try {
    if (on) storage().setItem(key, '1');
    else storage().removeItem(key);
  } catch {
    // Storage unavailable (private mode): the picker just shows again.
  }
}

export const rememberedProfile = () => read(() => localStorage, REMEMBER_KEY);

/** Saves the choice made in the picker, and closes it. */
export function profileChosen(remember: boolean) {
  write(() => localStorage, REMEMBER_KEY, remember);
  write(() => sessionStorage, CHOSEN_KEY, true);
  choiceChanged();
}

/** Signing out forgets it: the next sign-in asks again. */
export function forgetProfileChoice() {
  write(() => localStorage, REMEMBER_KEY, false);
  write(() => sessionStorage, CHOSEN_KEY, false);
  choiceChanged();
}

/** Whether "Who is watching?" has to be shown before the app. */
export function needsProfileChoice(status: Pick<WebAuthStatusDto, 'hasProfiles' | 'profileId'>): boolean {
  if (!status.hasProfiles) return false;
  // An app whose profile was deleted (or a server that lost it) must choose.
  if (!status.profileId) return true;
  return !rememberedProfile() && !read(() => sessionStorage, CHOSEN_KEY);
}

/**
 * "Switch profile" from the account menu opens the picker over the app.
 * `choices` counts the choices saved: the storage is not reactive, and choosing
 * the profile already in use (the administrator, say) gives the same status
 * back, so without it the gate kept showing the picker after a right PIN.
 */
export const useProfilePicker = create<{ open: boolean; choices: number; setOpen: (open: boolean) => void }>((set) => ({
  open: false,
  choices: 0,
  setOpen: (open) => set({ open })
}));

function choiceChanged() {
  useProfilePicker.setState((s) => ({ open: false, choices: s.choices + 1 }));
}

/**
 * The browser now acts as another profile: its permissions, progress and
 * channels change, so everything cached for the previous one goes, and the
 * live hubs reconnect as the new one.
 */
export async function applyProfileStatus(qc: QueryClient, status: WebAuthStatusDto) {
  await stopRealtime();
  qc.removeQueries({ predicate: (q) => q.queryKey[0] !== queryKeys.webAuthStatus[0] });
  qc.setQueryData(queryKeys.webAuthStatus, status);
}
