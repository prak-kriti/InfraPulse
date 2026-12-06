import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from './app';
import { AuthService } from './core/auth.service';
import { fakeAuth } from './core/test-helpers';

describe('App shell', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
  });

  const links = (el: HTMLElement) => Array.from(el.querySelectorAll('.nav-link')).map(a => a.textContent?.trim());

  it('shows no navigation when signed out', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    expect(links(fixture.nativeElement)).toEqual([]);
    expect(fixture.nativeElement.textContent).toContain('synthetic data only');
  });

  it('shows role-specific navigation; administrators get no complaint screens (BR-37)', async () => {
    TestBed.inject(AuthService).setSessionForTesting(fakeAuth('Administrator'));
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const nav = links(fixture.nativeElement);
    expect(nav).toContain('Tickets');
    expect(nav).toContain('Operations Portal');
    expect(nav).toContain('Users');
    expect(nav).toContain('Audit trail');
    expect(nav).not.toContain('Map');
    expect(nav).not.toContain('Dashboard');
  });

  it('hides navigation while a password change is required', async () => {
    TestBed.inject(AuthService).setSessionForTesting(fakeAuth('Officer', { mustChangePassword: true }));
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    expect(links(fixture.nativeElement)).toEqual([]);
  });
});
