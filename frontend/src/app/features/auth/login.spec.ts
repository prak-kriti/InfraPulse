import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { fakeAuth } from '../../core/test-helpers';
import { LoginPage } from './login';

describe('LoginPage', () => {
  let http: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [LoginPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    spyOn(router, 'navigateByUrl').and.resolveTo(true);
  });

  async function fill(email: string, password: string) {
    const fixture = TestBed.createComponent(LoginPage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const set = (sel: string, v: string) => {
      const input = el.querySelector<HTMLInputElement>(sel)!;
      input.value = v;
      input.dispatchEvent(new Event('input'));
    };
    set('#email', email);
    set('#password', password);
    return { fixture, el };
  }

  it('does not call the API when the form is invalid', async () => {
    const { fixture, el } = await fill('not-an-email', '');
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
    http.expectNone('/api/auth/login');
    expect(el.querySelectorAll('.is-invalid').length).toBe(2);
  });

  it('signs in and navigates to the role home', async () => {
    const { fixture } = await fill('officer.roads@infrapulse.example', 'Demo-Pass-2026');
    const done = fixture.componentInstance.submit();
    http.expectOne('/api/auth/login').flush(fakeAuth('Officer'));
    await done;
    expect(router.navigateByUrl).toHaveBeenCalledWith('/officer');
  });

  it('ignores external return URLs (open-redirect protection)', async () => {
    const { fixture } = await fill('citizen1@infrapulse.example', 'Demo-Pass-2026');
    fixture.componentRef.setInput('returnUrl', '//evil.example/');
    const done = fixture.componentInstance.submit();
    http.expectOne('/api/auth/login').flush(fakeAuth('Citizen'));
    await done;
    expect(router.navigateByUrl).toHaveBeenCalledWith('/citizen');
  });

  it('shows the API error message', async () => {
    const { fixture, el } = await fill('citizen1@infrapulse.example', 'wrong-password');
    const done = fixture.componentInstance.submit();
    http.expectOne('/api/auth/login').flush({ title: 'Invalid email or password.' }, { status: 401, statusText: 'Unauthorized' });
    await done;
    await fixture.whenStable();
    expect(el.querySelector('.alert-danger')?.textContent).toContain('Invalid email or password.');
  });
});
