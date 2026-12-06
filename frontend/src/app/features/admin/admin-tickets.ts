import { DatePipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { AdminApi, LookupApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import {
  AdminTicket, AdminTicketDashboard, AdminTicketQuery, AdminUser, COMPLAINT_STATUSES, PagedResult,
} from '../../core/models';
import { Alert, PriorityBadge, Spinner, StatusBadge, humanize } from '../../shared/ui';

/**
 * Administrator ticket dashboard. Shows de-identified references only (BR-37): ticket number, category, ward,
 * department, status and dates — never the title, description, citizen, photos or location. The administrator
 * routes each ticket to a handling officer of its department, who then calls the citizen.
 */
@Component({
  selector: 'ip-admin-tickets',
  imports: [DatePipe, FormsModule, StatusBadge, PriorityBadge, Alert, Spinner],
  template: `
    <h1 class="h3">Ticket dashboard</h1>
    <p class="small text-body-secondary">De-identified references only. Complaint content and citizen details stay with the department's officers.</p>

    @if (stats(); as s) {
      <div class="row row-cols-2 row-cols-md-5 g-2 mb-3">
        @for (t of tiles(s); track t.label) {
          <div class="col"><div class="card h-100"><div class="card-body p-2">
            <div class="small text-body-secondary">{{ t.label }}</div>
            <div class="fs-4 fw-semibold" [class.text-danger]="t.alert && t.value > 0">{{ t.value }}</div>
          </div></div></div>
        }
      </div>
      <div class="row g-3 mb-4">
        <div class="col-lg-6">
          <h2 class="h6 text-uppercase text-body-secondary">By department</h2>
          <table class="table table-sm small mb-0">
            <thead><tr><th>Department</th><th class="text-end">Open</th><th class="text-end">Not routed</th><th class="text-end">Overdue</th></tr></thead>
            <tbody>
              @for (d of s.byDepartment; track d.departmentId) {
                <tr>
                  <td><button type="button" class="btn btn-link btn-sm p-0" (click)="setFilter({ departmentId: d.departmentId })">{{ d.department }}</button></td>
                  <td class="text-end">{{ d.open }}</td><td class="text-end">{{ d.unassigned }}</td>
                  <td class="text-end" [class.text-danger]="d.overdue > 0">{{ d.overdue }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <div class="col-lg-6">
          <h2 class="h6 text-uppercase text-body-secondary">Officer workload</h2>
          <table class="table table-sm small mb-0">
            <thead><tr><th>Officer</th><th>Department</th><th class="text-end">Open tickets</th><th class="text-end">Calls (7d)</th></tr></thead>
            <tbody>
              @for (o of s.officerLoad; track o.officerId) {
                <tr><td>{{ o.officer }}</td><td>{{ o.department }}</td><td class="text-end">{{ o.openTickets }}</td><td class="text-end">{{ o.callsLast7Days }}</td></tr>
              } @empty { <tr><td colspan="4" class="text-body-secondary">No active officers.</td></tr> }
            </tbody>
          </table>
        </div>
      </div>
    }

    <form class="row g-2 align-items-end mb-3" (ngSubmit)="setFilter({ number: number.trim() || null })">
      <div class="col-md-2">
        <label class="form-label small mb-1" for="tn">Ticket number</label>
        <input id="tn" class="form-control form-control-sm" name="number" [(ngModel)]="number" />
      </div>
      <div class="col-6 col-md-2">
        <label class="form-label small mb-1" for="ts">Status</label>
        <select id="ts" class="form-select form-select-sm" name="status" [ngModel]="query().status ?? null" (ngModelChange)="setFilter({ status: $event })">
          <option [ngValue]="null">Any</option>
          @for (s of statuses; track s) { <option [ngValue]="s">{{ humanize(s) }}</option> }
        </select>
      </div>
      <div class="col-6 col-md-2">
        <label class="form-label small mb-1" for="td">Department</label>
        <select id="td" class="form-select form-select-sm" name="department" [ngModel]="query().departmentId ?? null" (ngModelChange)="setFilter({ departmentId: $event })">
          <option [ngValue]="null">Any</option>
          @for (d of lookups()?.departments ?? []; track d.id) { <option [ngValue]="d.id">{{ d.name }}</option> }
        </select>
      </div>
      <div class="col-6 col-md-2">
        <label class="form-label small mb-1" for="tw">Ward</label>
        <select id="tw" class="form-select form-select-sm" name="ward" [ngModel]="query().wardId ?? null" (ngModelChange)="setFilter({ wardId: $event })">
          <option [ngValue]="null">Any</option>
          @for (w of lookups()?.wards ?? []; track w.id) { <option [ngValue]="w.id">{{ w.name }}</option> }
        </select>
      </div>
      <div class="col-6 col-md-2 d-flex flex-column gap-1">
        <div class="form-check small mb-0">
          <input id="tu" type="checkbox" class="form-check-input" [ngModel]="!!query().unassigned" name="unassigned" (ngModelChange)="setFilter({ unassigned: $event || null })" />
          <label class="form-check-label" for="tu">Not routed</label>
        </div>
        <div class="form-check small mb-0">
          <input id="to" type="checkbox" class="form-check-input" [ngModel]="!!query().overdue" name="overdue" (ngModelChange)="setFilter({ overdue: $event || null })" />
          <label class="form-check-label" for="to">Overdue</label>
        </div>
      </div>
      <div class="col-md-2 d-flex gap-1">
        <button class="btn btn-sm btn-primary" type="submit">Go</button>
        <button class="btn btn-sm btn-outline-secondary" type="button" (click)="clear()">Clear</button>
      </div>
    </form>

    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />
    @if (result(); as r) {
      <div class="table-responsive">
        <table class="table table-hover align-middle small">
          <thead><tr><th>Ticket</th><th>Category · ward</th><th>Department</th><th>Status</th><th>Priority</th><th>Due</th><th>Calls</th><th style="min-width: 15rem">Handling officer</th></tr></thead>
          <tbody>
            @for (t of r.items; track t.id) {
              <tr [class.table-danger]="t.isOverdue">
                <td class="font-monospace">{{ t.ticketNumber }}<div class="text-body-secondary">{{ t.createdAt | date: 'mediumDate' }}</div></td>
                <td>{{ t.category }}<div class="text-body-secondary">{{ t.ward }}</div></td>
                <td>{{ t.department }}</td>
                <td><ip-status-badge [status]="t.status" /></td>
                <td><ip-priority-badge [priority]="t.priority" /></td>
                <td>{{ t.dueAt ? (t.dueAt | date: 'mediumDate') : '—' }} @if (t.isOverdue) { <span class="badge text-bg-danger">Overdue</span> }</td>
                <td>{{ t.callCount }} @if (t.lastCallAt) { <div class="text-body-secondary">{{ t.lastCallAt | date: 'short' }}</div> }</td>
                <td>
                  @if (isClosed(t)) {
                    {{ t.handlingOfficer ?? '—' }}
                  } @else {
                    <select class="form-select form-select-sm" [attr.aria-label]="'Handling officer for ' + t.ticketNumber"
                            [ngModel]="t.handlingOfficerId" (ngModelChange)="route(t, $event)" [disabled]="busy()">
                      <option [ngValue]="null" disabled>— route to officer —</option>
                      @for (o of officersFor(t.departmentId); track o.id) { <option [ngValue]="o.id">{{ o.fullName }}</option> }
                    </select>
                    @if (!officersFor(t.departmentId).length) { <div class="text-danger">No active officer in this department.</div> }
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="text-center text-body-secondary py-4">No tickets match these filters.</td></tr>
            }
          </tbody>
        </table>
      </div>
      <div class="d-flex justify-content-between align-items-center">
        <small class="text-body-secondary">{{ r.totalCount }} ticket(s)</small>
        <div class="btn-group">
          <button class="btn btn-sm btn-outline-secondary" [disabled]="r.page <= 1" (click)="setPage(r.page - 1)">Previous</button>
          <button class="btn btn-sm btn-outline-secondary" [disabled]="r.page * r.pageSize >= r.totalCount" (click)="setPage(r.page + 1)">Next</button>
        </div>
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class AdminTicketsPage {
  private readonly api = inject(AdminApi);
  protected readonly lookups = toSignal(inject(LookupApi).lookups());
  protected readonly statuses = COMPLAINT_STATUSES;
  protected readonly humanize = humanize;
  protected readonly query = signal<AdminTicketQuery>({ page: 1, pageSize: 25 });
  protected readonly stats = signal<AdminTicketDashboard | null>(null);
  protected readonly result = signal<PagedResult<AdminTicket> | null>(null);
  protected readonly officers = signal<AdminUser[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  private readonly reload = signal(0);
  protected number = '';

  constructor() {
    this.api.users({ role: 'Officer', pageSize: 100 }).subscribe({
      next: r => this.officers.set(r.items.filter(u => u.isActive)),
      error: e => this.error.set(errorMessage(e)),
    });
    effect(onCleanup => {
      this.reload();
      const sub = this.api.ticketDashboard().subscribe({ next: s => this.stats.set(s), error: e => this.error.set(errorMessage(e)) });
      onCleanup(() => sub.unsubscribe());
    });
    effect(onCleanup => {
      this.reload();
      const sub = this.api.tickets(this.query()).subscribe({
        next: r => this.result.set(r),
        error: e => this.error.set(errorMessage(e)),
      });
      onCleanup(() => sub.unsubscribe());
    });
  }

  protected tiles(s: AdminTicketDashboard) {
    return [
      { label: 'Total tickets', value: s.total, alert: false },
      { label: 'Open', value: s.open, alert: false },
      { label: 'Not routed to an officer', value: s.unassigned, alert: true },
      { label: 'Overdue', value: s.overdue, alert: true },
      { label: 'Resolved (30d)', value: s.resolvedLast30Days, alert: false },
    ];
  }

  protected officersFor(departmentId: number): AdminUser[] {
    return this.officers().filter(o => o.departmentId === departmentId);
  }

  protected isClosed(t: AdminTicket): boolean { return t.status === 'Resolved' || t.status === 'Rejected'; }

  protected async route(t: AdminTicket, officerId: string | null): Promise<void> {
    if (!officerId || officerId === t.handlingOfficerId) return;
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      await firstValueFrom(this.api.assignHandlingOfficer(t.id, officerId), { defaultValue: undefined });
      const name = this.officers().find(o => o.id === officerId)?.fullName ?? 'the officer';
      this.notice.set(`${t.ticketNumber} routed to ${name}.`);
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.reload.update(n => n + 1);
      this.busy.set(false);
    }
  }

  protected setFilter(patch: Partial<AdminTicketQuery>): void { this.query.update(q => ({ ...q, ...patch, page: 1 })); }
  protected setPage(page: number): void { this.query.update(q => ({ ...q, page })); }
  protected clear(): void { this.number = ''; this.query.set({ page: 1, pageSize: 25 }); }
}
