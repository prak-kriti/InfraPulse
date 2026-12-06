import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, finalize, firstValueFrom, map, shareReplay } from 'rxjs';
import { AuthResponse, Role, UserProfile } from './models';

/**
 * Session management.
 * - The short-lived access token is held in memory only (never localStorage), limiting XSS token theft.
 * - The refresh token is an HttpOnly, SameSite=Strict cookie scoped to /api/auth that JavaScript cannot read.
 * - On page load the session is restored by calling /api/auth/refresh.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  private readonly _user = signal<UserProfile | null>(null);
  private accessToken: string | null = null;
  private refreshInFlight: Observable<string> | null = null;

  readonly user = this._user.asReadonly();
  readonly isAuthenticated = computed(() => this._user() !== null);
  readonly role = computed(() => this._user()?.role ?? null);

  get token(): string | null { return this.accessToken; }

  hasRole(...roles: Role[]): boolean {
    const r = this.role();
    return r !== null && roles.includes(r);
  }

  /** Home route for each role. */
  homeFor(role: Role | null = this.role()): string {
    switch (role) {
      case 'Citizen': return '/citizen';
      case 'Officer': return '/officer';
      case 'FieldWorker': return '/worker';
      case 'Administrator': return '/admin/tickets';
      default: return '/login';
    }
  }

  login(email: string, password: string): Promise<UserProfile> {
    return firstValueFrom(this.http.post<AuthResponse>('/api/auth/login', { email, password }).pipe(map(r => this.accept(r))));
  }

  register(fullName: string, email: string, password: string, phoneNumber: string | null): Promise<UserProfile> {
    return firstValueFrom(this.http.post<AuthResponse>('/api/auth/register', { fullName, email, password, phoneNumber })
      .pipe(map(r => this.accept(r))));
  }

  changePassword(currentPassword: string, newPassword: string): Promise<UserProfile> {
    return firstValueFrom(this.http.post<AuthResponse>('/api/auth/change-password', { currentPassword, newPassword })
      .pipe(map(r => this.accept(r))));
  }

  forgotPassword(email: string): Promise<unknown> {
    return firstValueFrom(this.http.post('/api/auth/forgot-password', { email }));
  }

  resetPassword(email: string, token: string, newPassword: string): Promise<unknown> {
    return firstValueFrom(this.http.post('/api/auth/reset-password', { email, token, newPassword }));
  }

  /** Rotates the refresh cookie. Concurrent callers share one in-flight request (prevents false reuse detection). */
  refresh(): Observable<string> {
    this.refreshInFlight ??= this.http.post<AuthResponse>('/api/auth/refresh', {}).pipe(
      map(r => { this.accept(r); return r.accessToken; }),
      finalize(() => (this.refreshInFlight = null)),
      shareReplay(1),
    );
    return this.refreshInFlight;
  }

  /** Called once at start-up: silently restores a session from the refresh cookie if one exists. */
  async restoreSession(): Promise<void> {
    try { await firstValueFrom(this.refresh()); } catch { this.clear(); }
  }

  async logout(): Promise<void> {
    try { await firstValueFrom(this.http.post('/api/auth/logout', {})); } catch { /* ignore */ }
    this.clear();
    await this.router.navigateByUrl('/login');
  }

  /** Local sign-out (e.g. refresh failed). */
  clear(): void {
    this.accessToken = null;
    this._user.set(null);
  }

  private accept(r: AuthResponse): UserProfile {
    this.accessToken = r.accessToken;
    this._user.set(r.user);
    return r.user;
  }

  /** Exposed for tests. */
  setSessionForTesting(r: AuthResponse): void { this.accept(r); }

  /** Reflects a profile edit (e.g. a new display name) in the header without a new sign-in. */
  updateUser(patch: Partial<Pick<UserProfile, 'fullName'>>): void {
    this._user.update(u => (u ? { ...u, ...patch } : u));
  }
}
