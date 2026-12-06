import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { AuthService } from './auth.service';
import { authGuard, guestGuard, roleGuard } from './guards';
import { fakeAuth } from './test-helpers';

describe('route guards', () => {
  let auth: AuthService;
  let router: Router;
  const route = {} as ActivatedRouteSnapshot;
  const state = (url: string) => ({ url }) as RouterStateSnapshot;
  const run = (fn: () => unknown) => TestBed.runInInjectionContext(fn);
  const url = (r: unknown) => router.serializeUrl(r as UrlTree);

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    auth = TestBed.inject(AuthService);
    router = TestBed.inject(Router);
  });

  it('authGuard redirects anonymous users to login with a return URL', () => {
    expect(url(run(() => authGuard(route, state('/officer'))))).toBe('/login?returnUrl=%2Fofficer');
  });

  it('authGuard forces a password change first', () => {
    auth.setSessionForTesting(fakeAuth('Administrator', { mustChangePassword: true }));
    expect(url(run(() => authGuard(route, state('/admin/users'))))).toBe('/change-password');
    expect(run(() => authGuard(route, state('/change-password')))).toBeTrue();
  });

  it('roleGuard allows matching roles and sends others home', () => {
    auth.setSessionForTesting(fakeAuth('Citizen'));
    expect(run(() => roleGuard('Citizen')(route, state('/citizen')))).toBeTrue();
    expect(url(run(() => roleGuard('Administrator')(route, state('/admin/users'))))).toBe('/citizen');
  });

  it('guestGuard keeps signed-in users away from the login page', () => {
    expect(run(() => guestGuard(route, state('/login')))).toBeTrue();
    auth.setSessionForTesting(fakeAuth('FieldWorker'));
    expect(url(run(() => guestGuard(route, state('/login'))))).toBe('/worker');
  });
});
