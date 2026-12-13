import type { HttpClient } from '../http';
import type { ApiUserDto, ApiUserPermissionsDto, UserCreateRequest, UserUpdateRequest } from '../types/users';

const BASE = '/api/v1/users';

/** Users of the server, for the administrator (`403 forbidden` for anyone else). */
export function createUsersApi(http: HttpClient) {
  return {
    list: (signal?: AbortSignal) => http.get<ApiUserDto[]>(BASE, { signal }),
    get: (id: string, signal?: AbortSignal) => http.get<ApiUserDto>(`${BASE}/${encodeURIComponent(id)}`, { signal }),
    /** `409 password_not_set` without a web password; `400` for a repeated name or a short password. */
    create: (body: UserCreateRequest) => http.post<ApiUserDto>(BASE, body),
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
