import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { Profile } from '../../core/models';
import { fakeAuth } from '../../core/test-helpers';
import { ProfilePage } from './profile-page';

const profile: Profile = {
  id: 'id-Citizen', fullName: 'Test Citizen', email: 'citizen@infrapulse.test', role: 'Citizen', department: null,
  phoneNumber: '+91 50000 00101', createdAt: '2026-11-01T00:00:00Z', lastSignInAt: null,
};

describe('ProfilePage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [ProfilePage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).setSessionForTesting(fakeAuth('Citizen'));
  });

  afterEach(() => http.verify());

  it('shows the account and saves name and phone, updating the header name', async () => {
    const fixture = TestBed.createComponent(ProfilePage);
    fixture.detectChanges();
    http.expectOne('/api/profile').flush(profile);
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('citizen@infrapulse.test');
    expect(el.textContent).toContain('may call this number');

    const name = el.querySelector<HTMLInputElement>('#pn')!;
    name.value = 'Renamed Citizen';
    name.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    const req = http.expectOne('/api/profile');
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ fullName: 'Renamed Citizen', phoneNumber: '+91 50000 00101' });
    req.flush({ ...profile, fullName: 'Renamed Citizen' });
    await fixture.whenStable();
    expect(TestBed.inject(AuthService).user()!.fullName).toBe('Renamed Citizen');
  });
});
