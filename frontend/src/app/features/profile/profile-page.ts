import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ProfileApi } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/errors';
import { Profile } from '../../core/models';
import { Alert, Spinner, humanize } from '../../shared/ui';

/** "My profile" for every role: view account details, edit name and phone, change password. */
@Component({
  selector: 'ip-profile',
  imports: [DatePipe, FormsModule, RouterLink, Alert, Spinner],
  template: `
    <h1 class="h3">My profile</h1>
    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />
    @if (profile(); as p) {
      <div class="row g-4">
        <div class="col-lg-5">
          <div class="card h-100"><div class="card-body">
            <div class="d-flex align-items-center gap-3 mb-3">
              <div class="avatar rounded-circle d-flex align-items-center justify-content-center fw-semibold" aria-hidden="true">{{ initials(p.fullName) }}</div>
              <div>
                <div class="fs-5 fw-semibold">{{ p.fullName }}</div>
                <span class="badge text-bg-primary">{{ humanize(p.role) }}</span>
                @if (p.department) { <span class="badge text-bg-light border ms-1">{{ p.department }}</span> }
              </div>
            </div>
            <dl class="row small mb-0">
              <dt class="col-5">Email</dt><dd class="col-7">{{ p.email }}</dd>
              <dt class="col-5">Phone</dt><dd class="col-7">{{ p.phoneNumber ?? '—' }}</dd>
              <dt class="col-5">Member since</dt><dd class="col-7">{{ p.createdAt | date: 'mediumDate' }}</dd>
              <dt class="col-5">Previous sign-in</dt><dd class="col-7">{{ p.lastSignInAt ? (p.lastSignInAt | date: 'medium') : '—' }}</dd>
            </dl>
            <p class="small text-body-secondary mt-3 mb-0">
              Email, role and department are managed by an administrator. If you don't recognise the previous sign-in,
              change your password and tell an administrator.
            </p>
          </div></div>
        </div>
        <div class="col-lg-7">
          <div class="card mb-3"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Edit details</h2>
            <form (ngSubmit)="save()" #f="ngForm">
              <div class="mb-3">
                <label class="form-label" for="pn">Full name</label>
                <input id="pn" class="form-control" name="fullName" [(ngModel)]="fullName" required minlength="2" maxlength="100" />
              </div>
              <div class="mb-3">
                <label class="form-label" for="pp">Phone</label>
                <input id="pp" class="form-control" name="phone" type="tel" [(ngModel)]="phone" maxlength="20" placeholder="+91 98765 43210" />
                @if (p.role === 'Citizen') { <div class="form-text">Municipal officers may call this number about your complaints.</div> }
              </div>
              <button class="btn btn-primary" type="submit" [disabled]="busy() || f.invalid">Save</button>
            </form>
          </div></div>
          <div class="card"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Security</h2>
            <a class="btn btn-outline-primary btn-sm" routerLink="/change-password">Change password</a>
          </div></div>
        </div>
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
  styles: `.avatar { width: 3.5rem; height: 3.5rem; background: var(--bs-primary-bg-subtle); color: var(--bs-primary-text-emphasis); font-size: 1.25rem; }`,
})
export class ProfilePage {
  private readonly api = inject(ProfileApi);
  private readonly auth = inject(AuthService);
  protected readonly humanize = humanize;
  protected readonly profile = signal<Profile | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected fullName = '';
  protected phone = '';

  constructor() {
    this.api.get().subscribe({ next: p => this.show(p), error: e => this.error.set(errorMessage(e)) });
  }

  protected initials(name: string): string {
    return name.split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0]!.toUpperCase()).join('');
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      const p = await firstValueFrom(this.api.update({ fullName: this.fullName.trim(), phoneNumber: this.phone.trim() || null }));
      this.show(p);
      this.auth.updateUser({ fullName: p.fullName });
      this.notice.set('Profile saved.');
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }

  private show(p: Profile): void {
    this.profile.set(p);
    this.fullName = p.fullName;
    this.phone = p.phoneNumber ?? '';
  }
}
