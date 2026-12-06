import { AuthResponse, Role } from './models';

/** Builds a fake auth response for specs. */
export function fakeAuth(role: Role, extra: Partial<AuthResponse['user']> = {}): AuthResponse {
  return {
    accessToken: `token-${role}`,
    expiresAt: new Date(Date.now() + 900_000).toISOString(),
    user: {
      id: `id-${role}`, fullName: `Test ${role}`, email: `${role.toLowerCase()}@infrapulse.test`, role,
      departmentId: role === 'Officer' || role === 'FieldWorker' ? 1 : null,
      department: role === 'Officer' || role === 'FieldWorker' ? 'Roads' : null,
      mustChangePassword: false, ...extra,
    },
  };
}
