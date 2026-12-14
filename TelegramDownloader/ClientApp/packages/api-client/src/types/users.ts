// Users of the server: /api/v1/users (administrator) and their apps (/api/v1/web-auth/devices)

/** What a user may see. Empty lists: nothing. */
export interface ApiUserPermissionsDto {
  /** Parts of the app it may open. */
  sections: string[];
  /** Channels whose files it may browse and play. */
  channels: number[];
  /** Every channel, also those added later, except the hidden ones (those only when listed in `channels`). */
  allChannels?: boolean;
  /** Highest age rating of the library it may see; null: no limit. */
  maxAge?: number | null;
  /** May download files, also to keep them offline in its apps. */
  canDownload?: boolean;
}

/** The user of the request, in `GET /api/v1/web-auth/status`. */
export interface WebAuthUserDto {
  /** `default` for the administrator. */
  id: string;
  name: string;
  isAdmin: boolean;
  /** A profile of the administrator (no password of its own). */
  isProfile?: boolean;
  /** May download files and keep them offline (always true for the administrator). */
  canDownload?: boolean;
  /** Null for the administrator, who sees everything. */
  permissions?: ApiUserPermissionsDto | null;
}

/** An app signed in as a user. */
export interface ApiUserDeviceDto {
  id: string;
  name: string;
  createdUtc: string;
  lastUsedUtc?: string | null;
  /** The request was made with the key of this app. */
  current: boolean;
}

/** A user, as the administrator sees it. */
export interface ApiUserDto {
  id: string;
  name: string;
  disabled: boolean;
  /** A profile of the administrator: no password, chosen in "Who is watching?". */
  isProfile?: boolean;
  /** Switching to the profile asks for a PIN. */
  hasPin?: boolean;
  createdUtc: string;
  lastLoginUtc?: string | null;
  devices: ApiUserDeviceDto[];
  permissions: ApiUserPermissionsDto;
}

/** Body of `POST /api/v1/users`. */
export interface UserCreateRequest {
  name: string;
  /** At least 8 characters. */
  password: string;
}

/** Body of `POST /api/v1/users/profiles`. */
export interface UserProfileCreateRequest {
  name: string;
  /** Optional: 4 to 8 digits. */
  pin?: string | null;
}

/** Whether a profile (or the administrator) has a PIN. */
export interface UserPinStatusDto {
  hasPin: boolean;
}

/** Body of `PATCH /api/v1/users/{id}`: only what is sent changes. */
export interface UserUpdateRequest {
  name?: string;
  disabled?: boolean;
}

/** Body of `POST /api/v1/web-auth/devices`. */
export interface WebAuthDeviceLoginRequest {
  /** Empty or `admin`: the administrator. */
  username?: string;
  password: string;
  deviceName?: string;
}

/** Answer of `POST /api/v1/web-auth/devices`: the key is shown only once. */
export interface WebAuthDeviceTokenDto {
  token: string;
  device: ApiUserDeviceDto;
  user: WebAuthUserDto;
}
