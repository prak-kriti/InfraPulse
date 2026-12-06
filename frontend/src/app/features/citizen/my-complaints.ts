import { DatePipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CitizenApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { COMPLAINT_STATUSES, ComplaintStatus, ComplaintSummary, PagedResult } from '../../core/models';
import { Alert, Spinner, StatusBadge, humanize } from '../../shared/ui';

@Component({
  selector: 'ip-my-complaints',
  imports: [RouterLink, DatePipe, FormsModule, StatusBadge, Alert, Spinner],
  template: `
    <div class="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-3">
      <h1 class="h3 mb-0">My complaints</h1>
      <a class="btn btn-primary" routerLink="/citizen/new">+ Report an issue</a>
    </div>
    <div class="d-flex gap-2 align-items-center mb-3">
      <label class="form-label mb-0" for="status">Status</label>
      <select id="status" class="form-select w-auto" [ngModel]="status()" (ngModelChange)="status.set($event); page.set(1)">
        <option [ngValue]="null">All</option>
        @for (s of statuses; track s) { <option [ngValue]="s">{{ humanize(s) }}</option> }
      </select>
    </div>
    <ip-alert [message]="error()" />
    @if (result(); as r) {
      @if (r.items.length === 0) {
        <div class="text-center text-body-secondary py-5 border rounded bg-body-tertiary">
          <p class="mb-2">You haven't reported any issues{{ status() ? ' with this status' : '' }}.</p>
          <a routerLink="/citizen/new">Report your first issue</a>
        </div>
      } @else {
        <div class="list-group">
          @for (c of r.items; track c.id) {
            <a class="list-group-item list-group-item-action" [routerLink]="['/citizen/complaints', c.id]">
              <div class="d-flex justify-content-between flex-wrap gap-2">
                <div>
                  <div class="fw-semibold">{{ c.title }}</div>
                  <small class="text-body-secondary">{{ c.complaintNumber }} · {{ c.category }} · {{ c.ward }}</small>
                </div>
                <div class="text-end">
                  <ip-status-badge [status]="c.status" />
                  <div><small class="text-body-secondary">{{ c.createdAt | date: 'mediumDate' }}</small></div>
                </div>
              </div>
            </a>
          }
        </div>
        @if (r.totalCount > r.pageSize) {
          <nav class="d-flex justify-content-between align-items-center mt-3" aria-label="Pagination">
            <button class="btn btn-outline-secondary btn-sm" [disabled]="page() === 1" (click)="page.set(page() - 1)">Previous</button>
            <small>Page {{ r.page }} of {{ pages(r) }}</small>
            <button class="btn btn-outline-secondary btn-sm" [disabled]="page() >= pages(r)" (click)="page.set(page() + 1)">Next</button>
          </nav>
        }
      }
    } @else if (!error()) { <ip-spinner /> }`,
})
export class MyComplaintsPage {
  private readonly api = inject(CitizenApi);
  protected readonly statuses = COMPLAINT_STATUSES;
  protected readonly humanize = humanize;
  protected readonly status = signal<ComplaintStatus | null>(null);
  protected readonly page = signal(1);
  protected readonly result = signal<PagedResult<ComplaintSummary> | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(onCleanup => {
      const sub = this.api.list(this.status(), this.page()).subscribe({
        next: r => { this.result.set(r); this.error.set(null); },
        error: e => this.error.set(errorMessage(e)),
      });
      onCleanup(() => sub.unsubscribe());
    });
  }

  protected pages(r: PagedResult<unknown>): number { return Math.max(1, Math.ceil(r.totalCount / r.pageSize)); }
}
