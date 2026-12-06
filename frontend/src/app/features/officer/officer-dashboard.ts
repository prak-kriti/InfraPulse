import { DatePipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LookupApi, OfficerApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import {
  COMPLAINT_STATUSES, ComplaintSummary, OfficerDashboard, OfficerQueueQuery, PRIORITIES, PagedResult,
} from '../../core/models';
import { Alert, PriorityBadge, Spinner, StatusBadge, humanize } from '../../shared/ui';

@Component({
  selector: 'ip-officer-dashboard',
  imports: [DatePipe, FormsModule, RouterLink, StatusBadge, PriorityBadge, Alert, Spinner],
  template: `
    <div class="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-3">
      <h1 class="h3 mb-0">Department queue @if (stats(); as s) { <small class="text-body-secondary fs-6">· {{ s.department }}</small> }</h1>
      <div class="d-flex gap-2">
      <button type="button" class="btn btn-sm" [class.btn-primary]="query().mine" [class.btn-outline-primary]="!query().mine"
              [attr.aria-pressed]="!!query().mine" (click)="setFilter({ mine: query().mine ? null : true })">
        My tickets @if (stats(); as s) { <span class="badge text-bg-light">{{ s.myOpenTickets }}</span> }
      </button>
      <a class="btn btn-outline-primary btn-sm" routerLink="/officer/reopen-requests">
        Reopen requests @if (stats()?.pendingReopenRequests) { <span class="badge text-bg-warning">{{ stats()!.pendingReopenRequests }}</span> }
      </a>
      </div>
    </div>
    @if (query().mine) { <p class="small text-body-secondary">Showing tickets the administrator routed to you. You can call the citizen from each ticket.</p> }

    @if (stats(); as s) {
      <div class="row row-cols-2 row-cols-md-4 row-cols-xl-8 g-2 mb-4">
        @for (t of tiles(s); track t.label) {
          <div class="col">
            <button type="button" class="card h-100 w-100 text-start stat-tile" [class.border-primary]="t.status && query().status === t.status"
                    (click)="t.status ? setFilter({ status: query().status === t.status ? null : t.status }) : t.overdue ? setFilter({ overdue: query().overdue ? null : true }) : null">
              <span class="card-body p-2 d-block">
                <span class="d-block small text-body-secondary">{{ t.label }}</span>
                <span class="d-block fs-4 fw-semibold" [class.text-danger]="t.overdue && t.value > 0">{{ t.value }}</span>
              </span>
            </button>
          </div>
        }
      </div>
    }

    <form class="row g-2 align-items-end mb-3" (ngSubmit)="setFilter({ search: search })">
      <div class="col-md-3">
        <label class="form-label small mb-1" for="q">Search</label>
        <input id="q" class="form-control form-control-sm" name="search" [(ngModel)]="search" placeholder="Number or title" />
      </div>
      <div class="col-6 col-md-2">
        <label class="form-label small mb-1" for="fs">Status</label>
        <select id="fs" class="form-select form-select-sm" name="status" [ngModel]="query().status ?? null" (ngModelChange)="setFilter({ status: $event })">
          <option [ngValue]="null">Open (all)</option>
          @for (s of statuses; track s) { <option [ngValue]="s">{{ humanize(s) }}</option> }
        </select>
      </div>
      <div class="col-6 col-md-2">
        <label class="form-label small mb-1" for="fp">Priority</label>
        <select id="fp" class="form-select form-select-sm" name="priority" [ngModel]="query().priority ?? null" (ngModelChange)="setFilter({ priority: $event })">
          <option [ngValue]="null">Any</option>
          @for (p of priorities; track p) { <option [ngValue]="p">{{ p }}</option> }
        </select>
      </div>
      <div class="col-6 col-md-2">
        <label class="form-label small mb-1" for="fw">Ward</label>
        <select id="fw" class="form-select form-select-sm" name="ward" [ngModel]="query().wardId ?? null" (ngModelChange)="setFilter({ wardId: $event })">
          <option [ngValue]="null">Any</option>
          @for (w of lookups()?.wards ?? []; track w.id) { <option [ngValue]="w.id">{{ w.name }}</option> }
        </select>
      </div>
      <div class="col-6 col-md-2">
        <label class="form-label small mb-1" for="fc">Category</label>
        <select id="fc" class="form-select form-select-sm" name="category" [ngModel]="query().categoryId ?? null" (ngModelChange)="setFilter({ categoryId: $event })">
          <option [ngValue]="null">Any</option>
          @for (c of lookups()?.categories ?? []; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }
        </select>
      </div>
      <div class="col-md-1 d-flex gap-1">
        <button class="btn btn-sm btn-primary" type="submit">Go</button>
        <button class="btn btn-sm btn-outline-secondary" type="button" (click)="clear()">Clear</button>
      </div>
    </form>

    <ip-alert [message]="error()" />
    @if (result(); as r) {
      <div class="table-responsive">
        <table class="table table-hover align-middle small">
          <thead><tr><th>Number</th><th>Title</th><th>Ward</th><th>Status</th><th>Priority</th><th>Worker</th><th>Handling officer</th><th>Due</th></tr></thead>
          <tbody>
            @for (c of r.items; track c.id) {
              <tr [class.table-danger]="c.isOverdue">
                <td><a [routerLink]="['/officer/complaints', c.id]">{{ c.complaintNumber }}</a></td>
                <td>{{ c.title }}<div class="text-body-secondary">{{ c.category }}</div></td>
                <td>{{ c.ward }}</td>
                <td><ip-status-badge [status]="c.status" /></td>
                <td><ip-priority-badge [priority]="c.priority" /></td>
                <td>{{ c.assignedWorker ?? '—' }}</td>
                <td>{{ c.handlingOfficer ?? '—' }}</td>
                <td>{{ c.dueAt ? (c.dueAt | date: 'mediumDate') : '—' }} @if (c.isOverdue) { <span class="badge text-bg-danger">Overdue</span> }</td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="text-center text-body-secondary py-4">No complaints match these filters.</td></tr>
            }
          </tbody>
        </table>
      </div>
      <div class="d-flex justify-content-between align-items-center">
        <small class="text-body-secondary">{{ r.totalCount }} complaint(s)</small>
        <div class="btn-group">
          <button class="btn btn-sm btn-outline-secondary" [disabled]="r.page <= 1" (click)="setPage(r.page - 1)">Previous</button>
          <button class="btn btn-sm btn-outline-secondary" [disabled]="r.page * r.pageSize >= r.totalCount" (click)="setPage(r.page + 1)">Next</button>
        </div>
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
  styles: `.stat-tile { cursor: pointer; background: var(--bs-body-bg); }`,
})
export class OfficerDashboardPage {
  private readonly api = inject(OfficerApi);
  protected readonly lookups = toSignal(inject(LookupApi).lookups());
  protected readonly statuses = COMPLAINT_STATUSES;
  protected readonly priorities = PRIORITIES;
  protected readonly humanize = humanize;
  protected readonly query = signal<OfficerQueueQuery>({ page: 1, pageSize: 20 });
  protected readonly stats = signal<OfficerDashboard | null>(null);
  protected readonly result = signal<PagedResult<ComplaintSummary> | null>(null);
  protected readonly error = signal<string | null>(null);
  protected search = '';

  constructor() {
    this.api.dashboard().subscribe({ next: s => this.stats.set(s), error: e => this.error.set(errorMessage(e)) });
    effect(onCleanup => {
      const sub = this.api.queue(this.query()).subscribe({
        next: r => { this.result.set(r); this.error.set(null); },
        error: e => this.error.set(errorMessage(e)),
      });
      onCleanup(() => sub.unsubscribe());
    });
  }

  protected tiles(s: OfficerDashboard) {
    return [
      { label: 'New', value: s.submitted, status: 'Submitted' as const },
      { label: 'Verified', value: s.verified, status: 'Verified' as const },
      { label: 'Assigned', value: s.assigned, status: 'Assigned' as const },
      { label: 'In progress', value: s.inProgress, status: 'InProgress' as const },
      { label: 'Pending review', value: s.pendingReview, status: 'PendingReview' as const },
      { label: 'Reopened', value: s.reopened, status: 'Reopened' as const },
      { label: 'Overdue', value: s.overdue, status: null, overdue: true },
      { label: 'Resolved (30d)', value: s.resolvedLast30Days, status: null },
    ];
  }

  protected setFilter(patch: Partial<OfficerQueueQuery>): void { this.query.update(q => ({ ...q, ...patch, page: 1 })); }
  protected setPage(page: number): void { this.query.update(q => ({ ...q, page })); }
  protected clear(): void { this.search = ''; this.query.set({ page: 1, pageSize: 20 }); }
}
