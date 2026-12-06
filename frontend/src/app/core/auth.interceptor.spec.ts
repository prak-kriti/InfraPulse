import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';
import { fakeAuth } from './test-helpers';

describe('authInterceptor', () => {
  let http: HttpClient;
  let ctrl: HttpTestingController;
  let auth: AuthService;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpClient);
    ctrl = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    router = TestBed.inject(Router);
    spyOn(router, 'navigateByUrl').and.resolveTo(true);
    spyOn(router, 'navigate').and.resolveTo(true);
  });

  afterEach(() => ctrl.verify());

  it('attaches the bearer token to API calls only', () => {
    auth.setSessionForTesting(fakeAuth('Officer'));
    http.get('/api/officer/dashboard').subscribe();
    http.get('https://tile.openstreetmap.org/1/1/1.png').subscribe();
    expect(ctrl.expectOne('/api/officer/dashboard').request.headers.get('Authorization')).toBe('Bearer token-Officer');
    expect(ctrl.expectOne('https://tile.openstreetmap.org/1/1/1.png').request.headers.has('Authorization')).toBeFalse();
  });

  it('refreshes once on 401 and retries with the new token', async () => {
    auth.setSessionForTesting(fakeAuth('Citizen'));
    const result = firstValueFrom(http.get<{ ok: boolean }>('/api/complaints'));
    ctrl.expectOne('/api/complaints').flush(null, { status: 401, statusText: 'Unauthorized' });
    ctrl.expectOne('/api/auth/refresh').flush({ ...fakeAuth('Citizen'), accessToken: 'fresh' });
    const retry = ctrl.expectOne('/api/complaints');
    expect(retry.request.headers.get('Authorization')).toBe('Bearer fresh');
    retry.flush({ ok: true });
    expect(await result).toEqual({ ok: true });
  });

  it('signs out locally when refresh fails', async () => {
    auth.setSessionForTesting(fakeAuth('Citizen'));
    const result = firstValueFrom(http.get('/api/complaints'));
    ctrl.expectOne('/api/complaints').flush(null, { status: 401, statusText: 'Unauthorized' });
    ctrl.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    await expectAsync(result).toBeRejected();
    expect(auth.user()).toBeNull();
    expect(router.navigate).toHaveBeenCalledWith(['/login'], { queryParams: { expired: 1 } });
  });

  it('does not try to refresh after a failed login', async () => {
    const result = firstValueFrom(http.post('/api/auth/login', {}));
    ctrl.expectOne('/api/auth/login').flush({ title: 'Invalid' }, { status: 401, statusText: 'Unauthorized' });
    await expectAsync(result).toBeRejected();
    ctrl.expectNone('/api/auth/refresh');
  });

  it('redirects to change-password when the API requires it', async () => {
    auth.setSessionForTesting(fakeAuth('Officer', { mustChangePassword: true }));
    const result = firstValueFrom(http.get('/api/officer/dashboard'));
    ctrl.expectOne('/api/officer/dashboard').flush({ code: 'password_change_required' }, { status: 403, statusText: 'Forbidden' });
    await expectAsync(result).toBeRejected();
    expect(router.navigateByUrl).toHaveBeenCalledWith('/change-password');
  });
});
