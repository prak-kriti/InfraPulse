import { DatePipe } from '@angular/common';
import { Component, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { AdminApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { UserDetail } from '../../core/models';
import { Alert, Spinner, humanize } from '../../shared/ui';
import { temporaryPassword } from './admin-users';

/**
 * Account monitoring for one user (any role): status, sign-ins, sessions, de-identified workload counts and
 * recent account activity (event types and times only, BR-37), plus security actions.
 */
@Component({
  selector: 'ip-admin-user-detail',
  imports: [DatePipe, RouterLink, Alert, Spinner],
  template: `
    <p><a routerLink="/admin/users">&larr; Users</a></p>
    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />
    @if (d(); as d) {
      <div class="d-flex flex-wrap align-items-center gap-2 mb-3">
        <h1 class="h3 mb-0">{{ d.user.fullName }}</h1>
        <span class="badge text-bg-primary">{{ humanize(d.user.role) }}</span>
        <span class="badge" [class.text-bg-success]="d.user.isActive" [class.text-bg-secondary]="!d.user.isActive">{{ d.user.isActive ? 'Active' : 'Inactive' }}</span>
        @if (d.lockoutEnd) { <span class="badge text-bg-danger">Locked until {{ d.lockoutEnd | date: 'short' }}</span> }
        @if (d.user.mustChangePassword) { <span class="badge text-bg-warning">Must change temporary password</span> }
      </div>

      <div class="row row-cols-2 row-cols-md-3 row-cols-xl-6 g-2 mb-4">
        <div class="col"><div class="card h-100"><div class="card-body p-2">
          <div class="small text-body-secondary">Last sign-in</div>
          <div class="fw-semibold">{{ d.lastSignInAt ? (d.lastSignInAt | date: 'short') : 'Never' }}</div></div></div></div>
        <div class="col"><div class="card h-100"><div class="card-body p-2">
          <div class="small text-body-secondary">Active sessions</div><div class="fs-4 fw-semibold">{{ d.activeSessions }}</div></div></div></div>
        <div class="col"><div class="card h-100"><div class="card-body p-2">
          <div class="small text-body-secondary">Failed sign-ins</div>
          <div class="fs-4 fw-semibold" [class.text-danger]="d.failedSignIns > 0">{{ d.failedSignIns }}</div></div></div></div>
        @for (w of d.workload; track w.label) {
          <div class="col"><div class="card h-100"><div class="card-body p-2">
            <div class="small text-body-secondary">{{ w.label }}</div><div class="fs-4 fw-semibold">{{ w.count }}</div></div></div></div>
        }
      </div>

      <div class="row g-4">
        <div class="col-lg-5">
          <div class="card mb-3"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Account</h2>
            <dl class="row small mb-0">
              <dt class="col-4">Email</dt><dd class="col-8">{{ d.user.email }}</dd>
              <dt class="col-4">Phone</dt><dd class="col-8">{{ d.phoneNumber ?? '—' }}</dd>
              <dt class="col-4">Department</dt><dd class="col-8">{{ d.user.department ?? '—' }}</dd>
              <dt class="col-4">Created</dt><dd class="col-8">{{ d.user.createdAt | date: 'medium' }}</dd>
            </dl>
          </div></div>
          <div class="card"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Security actions</h2>
            <div class="d-flex flex-wrap gap-2">
              <button class="btn btn-sm btn-outline-warning" [disabled]="busy()" (click)="act(api.signOutEverywhere(d.user.id), 'All sessions of this account have been ended.', 'End every session of this account now?')">Sign out everywhere</button>
              @if (d.lockoutEnd) {
                <button class="btn btn-sm btn-outline-primary" [disabled]="busy()" (click)="act(api.unlock(d.user.id), 'Account unlocked.')">Unlock</button>
              }
              <button class="btn btn-sm btn-outline-secondary" [disabled]="busy()" (click)="reset(d.user.id)">Reset password</button>
            </div>
            @if (tempPassword()) {
              <div class="alert alert-warning small mt-3 mb-0">Temporary password (shown once): <code>{{ tempPassword() }}</code></div>
            }
            <p class="small text-body-secondary mt-3 mb-0">Edit the name, department, role and active status on the <a routerLink="/admin/users">Users</a> page.</p>
          </div></div>
        </div>
        <div class="col-lg-7">
          <div class="card"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Recent account activity</h2>
            <p class="small text-body-secondary">Event types and times only, no complaint content (BR-37).</p>
            <table class="table table-sm small mb-0">
              <thead><tr><th>When</th><th>Event</th><th>Record</th><th>By</th></tr></thead>
              <tbody>
                @for (e of d.recentActivity; track $index) {
                  <tr><td class="text-nowrap">{{ e.occurredAt | date: 'short' }}</td><td><code>{{ e.eventType }}</code></td>
                    <td>{{ e.entityType ?? '—' }}</td><td>{{ e.byThisUser ? 'This user' : (e.actorRole ?? 'System') }}</td></tr>
                } @empty { <tr><td colspan="4" class="text-body-secondary">No activity recorded yet.</td></tr> }
              </tbody>
            </table>
          </div></div>
        </div>
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class AdminUserDetailPage {
  protected readonly api = inject(AdminApi);
  readonly id = input.required<string>();
  protected readonly humanize = humanize;
  protected readonly d = signal<UserDetail | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly tempPassword = signal<string | null>(null);

  constructor() {
    effect(() => { void this.load(this.id()); });
  }

  private async load(id: string): Promise<void> {
    try {
      this.d.set(await firstValueFrom(this.api.userDetail(id)));
    } catch (e) {
      this.error.set(errorMessage(e));
    }
  }

  protected async reset(id: string): Promise<void> {
    const temp = temporaryPassword();
    await this.act(this.api.resetPassword(id, temp), 'Password reset; the user has been signed out.', 'Reset this password and sign the user out?');
    if (!this.error()) this.tempPassword.set(temp);
  }

  protected async act(request: Observable<unknown>, success: string, confirmText?: string): Promise<void> {
    if (confirmText && !confirm(confirmText)) return;
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      await firstValueFrom(request, { defaultValue: undefined });
      this.notice.set(success);
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      await this.load(this.id());
      this.busy.set(false);
    }
  }
}
