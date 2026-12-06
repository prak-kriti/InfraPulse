import { DatePipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { AdminApi, LookupApi } from '../../core/api.service';
import { toApiError } from '../../core/errors';
import { AdminUser, PagedResult, ROLES, Role } from '../../core/models';
import { Alert, Spinner, humanize } from '../../shared/ui';

const needsDept = (r: Role) => r === 'Officer' || r === 'FieldWorker';

/** Generates a policy-compliant temporary password (the user must change it on first sign-in). */
export function temporaryPassword(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(9));
  const body = Array.from(bytes, b => 'abcdefghjkmnpqrstuvwxyz23456789'[b % 31]).join('');
  return `Tmp-${body}A7`;
}

interface Editing { id: string | null; fullName: string; email: string; role: Role; departmentId: number | null; isActive: boolean; temporaryPassword: string; }

@Component({
  selector: 'ip-admin-users',
  imports: [DatePipe, FormsModule, RouterLink, Alert, Spinner],
  template: `
    <div class="d-flex justify-content-between align-items-center mb-3">
      <h1 class="h3 mb-0">Users</h1>
      <button class="btn btn-primary btn-sm" (click)="startCreate()">+ New staff account</button>
    </div>
    <p class="small text-body-secondary">Administrators manage accounts and roles only; they have no access to complaint content (BR-37). Citizens self-register.</p>
    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />

    @if (editing(); as e) {
      <div class="card mb-3 border-primary"><div class="card-body">
        <h2 class="h6">{{ e.id ? 'Edit ' + e.email : 'Create staff account' }}</h2>
        <div class="row g-2">
          <div class="col-md-4"><label class="form-label small" for="fn">Full name</label><input id="fn" class="form-control form-control-sm" [(ngModel)]="e.fullName" maxlength="100" /></div>
          @if (!e.id) { <div class="col-md-4"><label class="form-label small" for="em">Email</label><input id="em" type="email" class="form-control form-control-sm" [(ngModel)]="e.email" /></div> }
          <div class="col-md-2"><label class="form-label small" for="ro">Role</label>
            <select id="ro" class="form-select form-select-sm" [(ngModel)]="e.role">
              @for (r of roles; track r) { <option [value]="r" [disabled]="!e.id && r === 'Citizen'">{{ humanize(r) }}</option> }
            </select></div>
          <div class="col-md-2"><label class="form-label small" for="dp">Department</label>
            <select id="dp" class="form-select form-select-sm" [(ngModel)]="e.departmentId" [disabled]="!needsDept(e.role)">
              <option [ngValue]="null">—</option>
              @for (d of lookups()?.departments ?? []; track d.id) { <option [ngValue]="d.id">{{ d.name }}</option> }
            </select></div>
          @if (e.id) {
            <div class="col-md-2 form-check ms-2 mt-4"><input id="ac" type="checkbox" class="form-check-input" [(ngModel)]="e.isActive" /><label class="form-check-label small" for="ac">Active</label></div>
          } @else {
            <div class="col-md-4"><label class="form-label small" for="tp">Temporary password</label>
              <div class="input-group input-group-sm"><input id="tp" class="form-control font-monospace" [(ngModel)]="e.temporaryPassword" />
                <button class="btn btn-outline-secondary" type="button" (click)="e.temporaryPassword = tmp()">New</button></div>
              <div class="form-text">Share it securely; the user must change it at first sign-in.</div></div>
          }
        </div>
        <div class="mt-3 d-flex gap-2">
          <button class="btn btn-primary btn-sm" (click)="save(e)" [disabled]="busy()">Save</button>
          <button class="btn btn-outline-secondary btn-sm" (click)="editing.set(null)">Cancel</button>
        </div>
      </div></div>
    }

    <form class="row g-2 mb-2" (ngSubmit)="reload()">
      <div class="col-md-4"><input class="form-control form-control-sm" name="s" [(ngModel)]="search" placeholder="Search name or email" aria-label="Search users" /></div>
      <div class="col-md-3"><select class="form-select form-select-sm" name="r" [(ngModel)]="roleFilter" (ngModelChange)="reload()" aria-label="Role filter">
        <option [ngValue]="null">All roles</option>@for (r of roles; track r) { <option [ngValue]="r">{{ humanize(r) }}</option> }</select></div>
      <div class="col-md-2"><button class="btn btn-sm btn-outline-primary" type="submit">Search</button></div>
    </form>

    @if (result(); as r) {
      <div class="table-responsive"><table class="table table-sm align-middle small">
        <thead><tr><th>Name</th><th>Email</th><th>Role</th><th>Department</th><th>Status</th><th>Created</th><th></th></tr></thead>
        <tbody>
          @for (u of r.items; track u.id) {
            <tr [class.text-body-secondary]="!u.isActive">
              <td><a [routerLink]="['/admin/users', u.id]">{{ u.fullName }}</a></td><td>{{ u.email }}</td><td>{{ humanize(u.role) }}</td><td>{{ u.department ?? '—' }}</td>
              <td>
                @if (!u.isActive) { <span class="badge text-bg-secondary">Inactive</span> }
                @if (u.isLockedOut) { <span class="badge text-bg-danger">Locked</span> }
                @if (u.mustChangePassword) { <span class="badge text-bg-warning">Temp password</span> }
                @if (u.isActive && !u.isLockedOut && !u.mustChangePassword) { <span class="badge text-bg-success">Active</span> }
              </td>
              <td>{{ u.createdAt | date: 'mediumDate' }}</td>
              <td class="text-end text-nowrap">
                <button class="btn btn-link btn-sm p-0 me-2" (click)="startEdit(u)">Edit</button>
                <button class="btn btn-link btn-sm p-0" (click)="resetPassword(u)">Reset password</button>
              </td>
            </tr>
          } @empty { <tr><td colspan="7" class="text-center text-body-secondary">No users.</td></tr> }
        </tbody>
      </table></div>
      <div class="d-flex justify-content-between small">
        <span>{{ r.totalCount }} user(s)</span>
        <span class="btn-group">
          <button class="btn btn-sm btn-outline-secondary" [disabled]="page() <= 1" (click)="page.set(page() - 1)">Previous</button>
          <button class="btn btn-sm btn-outline-secondary" [disabled]="page() * r.pageSize >= r.totalCount" (click)="page.set(page() + 1)">Next</button>
        </span>
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class AdminUsersPage {
  private readonly api = inject(AdminApi);
  protected readonly lookups = toSignal(inject(LookupApi).lookups());
  protected readonly roles = ROLES;
  protected readonly humanize = humanize;
  protected readonly needsDept = needsDept;
  protected readonly tmp = temporaryPassword;
  protected readonly page = signal(1);
  private readonly refresh = signal(0);
  protected readonly result = signal<PagedResult<AdminUser> | null>(null);
  protected readonly editing = signal<Editing | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  private original: AdminUser | null = null;
  protected search = '';
  protected roleFilter: Role | null = null;

  constructor() {
    effect(onCleanup => {
      this.refresh();
      const sub = this.api.users({ search: this.search || null, role: this.roleFilter, page: this.page(), pageSize: 25 }).subscribe({
        next: r => this.result.set(r),
        error: e => this.error.set(toApiError(e).message),
      });
      onCleanup(() => sub.unsubscribe());
    });
  }

  protected reload(): void { this.page.set(1); this.refresh.update(n => n + 1); }

  protected startCreate(): void {
    this.original = null;
    this.editing.set({ id: null, fullName: '', email: '', role: 'Officer', departmentId: null, isActive: true, temporaryPassword: temporaryPassword() });
  }

  protected startEdit(u: AdminUser): void {
    this.original = u;
    this.editing.set({ id: u.id, fullName: u.fullName, email: u.email, role: u.role, departmentId: u.departmentId, isActive: u.isActive, temporaryPassword: '' });
  }

  protected async save(e: Editing): Promise<void> {
    const dept = needsDept(e.role) ? e.departmentId : null;
    if (!e.id) {
      const ok = await this.run(this.api.createUser({ fullName: e.fullName.trim(), email: e.email.trim(), role: e.role, departmentId: dept, temporaryPassword: e.temporaryPassword }),
        `Account created for ${e.email}. Temporary password: ${e.temporaryPassword}`);
      if (ok) this.editing.set(null);
      return;
    }
    const o = this.original!;
    if (o.role !== e.role || (o.departmentId !== dept && needsDept(e.role))) {
      if (!confirm(`Change ${o.email} to ${humanize(e.role)}? Their existing sessions will be signed out.`)) return;
      if (!await this.run(this.api.changeRole(e.id, e.role, dept), 'Role updated.')) return;
    }
    if (await this.run(this.api.updateUser(e.id, { fullName: e.fullName.trim(), departmentId: dept, isActive: e.isActive }), 'User updated.')) {
      this.editing.set(null);
    }
  }

  protected async resetPassword(u: AdminUser): Promise<void> {
    const pwd = temporaryPassword();
    if (!confirm(`Reset the password for ${u.email}? They will be signed out and must change the temporary password at next sign-in.`)) return;
    await this.run(this.api.resetPassword(u.id, pwd), `Temporary password for ${u.email}: ${pwd}`);
  }

  private async run(req: Observable<unknown>, success: string): Promise<boolean> {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      await firstValueFrom(req, { defaultValue: undefined });
      this.notice.set(success);
      this.refresh.update(n => n + 1);
      return true;
    } catch (err) {
      this.error.set(toApiError(err).message);
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}
