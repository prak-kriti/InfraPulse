import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AuthService } from './auth.service';
import { fakeAuth } from './test-helpers';

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('stores the access token in memory and exposes the user after login', async () => {
    const pending = auth.login('officer@infrapulse.test', 'pw');
    const req = http.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ email: 'officer@infrapulse.test', password: 'pw' });
    req.flush(fakeAuth('Officer'));

    const user = await pending;
    expect(user.role).toBe('Officer');
    expect(auth.token).toBe('token-Officer');
    expect(auth.isAuthenticated()).toBeTrue();
    expect(localStorage.getItem('token')).toBeNull();
  });

  it('maps each role to its home route', () => {
    expect(auth.homeFor('Citizen')).toBe('/citizen');
    expect(auth.homeFor('Officer')).toBe('/officer');
    expect(auth.homeFor('FieldWorker')).toBe('/worker');
    expect(auth.homeFor('Administrator')).toBe('/admin/tickets');
    expect(auth.homeFor(null)).toBe('/login');
  });

  it('shares a single in-flight refresh between concurrent callers', async () => {
    const a = firstValueFrom(auth.refresh());
    const b = firstValueFrom(auth.refresh());
    http.expectOne('/api/auth/refresh').flush(fakeAuth('Citizen'));
    expect(await a).toBe('token-Citizen');
    expect(await b).toBe('token-Citizen');
  });

  it('clears the session when restore fails', async () => {
    auth.setSessionForTesting(fakeAuth('Citizen'));
    const restore = auth.restoreSession();
    http.expectOne('/api/auth/refresh').flush({ title: 'no' }, { status: 401, statusText: 'Unauthorized' });
    await restore;
    expect(auth.user()).toBeNull();
    expect(auth.token).toBeNull();
  });

  it('hasRole checks the current role', () => {
    auth.setSessionForTesting(fakeAuth('FieldWorker'));
    expect(auth.hasRole('FieldWorker')).toBeTrue();
    expect(auth.hasRole('Officer', 'Administrator')).toBeFalse();
  });
});
