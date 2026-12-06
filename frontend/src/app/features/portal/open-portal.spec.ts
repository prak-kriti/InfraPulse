import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { fakeAuth } from '../../core/test-helpers';
import { OpenPortalPage, portalTarget } from './open-portal';

describe('portalTarget', () => {
  it('only allows return paths inside the Portal', () => {
    expect(portalTarget('/portal/Operations?Mine=true')).toBe('/portal/Operations?Mine=true');
    expect(portalTarget('/portal')).toBe('/portal');
    expect(portalTarget(undefined)).toBe('/portal/');
    expect(portalTarget('https://evil.example/portal/')).toBe('/portal/');
    expect(portalTarget('//evil.example/portal/')).toBe('/portal/');
    expect(portalTarget('/portal//evil.example')).toBe('/portal/');
    expect(portalTarget('/portalx')).toBe('/portal/');
    expect(portalTarget('/admin/users')).toBe('/portal/');
  });
});

describe('OpenPortalPage', () => {
  let http: HttpTestingController;
  let submitted: HTMLFormElement | null;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [OpenPortalPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).setSessionForTesting(fakeAuth('Officer'));
    submitted = null;
    spyOn(HTMLFormElement.prototype, 'submit').and.callFake(function (this: HTMLFormElement) { submitted = this; });
  });

  afterEach(() => {
    submitted?.remove();
    http.verify();
  });

  it('posts a single-use ticket to the Portal instead of putting it in the URL', async () => {
    const fixture = TestBed.createComponent(OpenPortalPage);
    fixture.componentRef.setInput('returnUrl', '/portal/Operations');
    fixture.detectChanges();
    const req = http.expectOne('/api/auth/portal-ticket');
    expect(req.request.method).toBe('POST');
    req.flush({ ticket: 'abc123', expiresAt: '2026-12-06T10:00:00Z' });
    await fixture.whenStable();

    expect(submitted).not.toBeNull();
    expect(submitted!.method.toLowerCase()).toBe('post');
    expect(new URL(submitted!.action).pathname).toBe('/portal/Account/Sso');
    expect(new URL(submitted!.action).search).toBe('');
    const fields = Object.fromEntries(Array.from(submitted!.querySelectorAll('input')).map(i => [i.name, i.value]));
    expect(fields).toEqual({ ticket: 'abc123', returnUrl: '/portal/Operations' });
  });

  it('shows an error when the API refuses a ticket', async () => {
    const fixture = TestBed.createComponent(OpenPortalPage);
    fixture.detectChanges();
    http.expectOne('/api/auth/portal-ticket').flush({ title: 'Forbidden', code: 'forbidden' }, { status: 403, statusText: 'Forbidden' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(submitted).toBeNull();
    expect(fixture.nativeElement.querySelector('.alert')).not.toBeNull();
  });
});
