import type { HttpClient } from '../http';
import type { ApiUserDto, ApiUserPermissionsDto, UserCreateRequest, UserPinStatusDto, UserProfileCreateRequest, UserUpdateRequest } from '../types/users';

const BASE = '/api/v1/users';

/** Users of the server, for the administrator (`403 forbidden` for anyone else). */
export function createUsersApi(http: HttpClient) {
  return {
    list: (signal?: AbortSignal) => http.get<ApiUserDto[]>(BASE, { signal }),
    get: (id: string, signal?: AbortSignal) => http.get<ApiUserDto>(`${BASE}/${encodeURIComponent(id)}`, { signal }),
    /** `409 password_not_set` without a web password; `400` for a repeated name or a short password. */
    create: (body: UserCreateRequest) => http.post<ApiUserDto>(BASE, body),
    /** A profile of the administrator: no password, an optional PIN of 4 to 8 digits. */
    createProfile: (body: UserProfileCreateRequest) => http.post<ApiUserDto>(`${BASE}/profiles`, body),
    /** Whether the administrator has a PIN. */
    adminPin: (signal?: AbortSignal) => http.get<UserPinStatusDto>(`${BASE}/default/pin`, { signal }),
    /** Sets (4 to 8 digits) or removes (null) the PIN of a profile or of the administrator (`default`). */
    setPin: (id: string, pin: string | null) => http.put<UserPinStatusDto>(`${BASE}/${encodeURIComponent(id)}/pin`, { pin }),
    update: (id: string, body: UserUpdateRequest) => http.patch<ApiUserDto>(`${BASE}/${encodeURIComponent(id)}`, body),
    setPassword: (id: string, password: string) => http.put<ApiUserDto>(`${BASE}/${encodeURIComponent(id)}/password`, { password }),
    /** What the user may see: sections (`library`), channels and the highest age. */
    setPermissions: (id: string, permissions: ApiUserPermissionsDto) =>
      http.put<ApiUserDto>(`${BASE}/${encodeURIComponent(id)}/permissions`, permissions),
    removeDevice: (id: string, deviceId: string) =>
      http.delete<ApiUserDto>(`${BASE}/${encodeURIComponent(id)}/devices/${encodeURIComponent(deviceId)}`),
    remove: (id: string) => http.delete<void>(`${BASE}/${encodeURIComponent(id)}`)
  };
}

export type UsersApi = ReturnType<typeof createUsersApi>;
