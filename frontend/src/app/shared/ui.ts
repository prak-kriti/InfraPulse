import { DatePipe } from '@angular/common';
import { Component, computed, input } from '@angular/core';
import { AssignmentStatus, ComplaintStatus, Priority } from '../core/models';

/** "PendingReview" -> "Pending review" */
export function humanize(value: string | null | undefined): string {
  if (!value) return '';
  const spaced = value.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
  return spaced.charAt(0).toUpperCase() + spaced.slice(1);
}

export function statusClass(s: ComplaintStatus | AssignmentStatus): string {
  switch (s) {
    case 'Submitted': case 'Pending': return 'text-bg-secondary';
    case 'Verified': case 'Reopened': case 'Accepted': return 'text-bg-warning';
    case 'Assigned': case 'InProgress': return 'text-bg-info';
    case 'PendingReview': return 'text-bg-primary';
    case 'Resolved': case 'Completed': return 'text-bg-success';
    case 'Rejected': case 'Declined': case 'Cancelled': return 'text-bg-dark';
    default: return 'text-bg-light';
  }
}

export function priorityClass(p: Priority | null): string {
  switch (p) {
    case 'Critical': return 'text-bg-danger';
    case 'High': return 'text-bg-warning';
    case 'Medium': return 'text-bg-info';
    default: return 'text-bg-light border';
  }
}

export const STATUS_COLORS: Record<ComplaintStatus, string> = {
  Submitted: '#6c757d', Verified: '#d39e00', Rejected: '#343a40', Assigned: '#0aa2c0', InProgress: '#0d6efd',
  PendingReview: '#6f42c1', Resolved: '#198754', Reopened: '#fd7e14',
};

@Component({
  selector: 'ip-status-badge',
  template: `<span class="badge rounded-pill" [class]="cls()">{{ label() }}</span>`,
})
export class StatusBadge {
  readonly status = input.required<ComplaintStatus | AssignmentStatus>();
  protected readonly cls = computed(() => statusClass(this.status()));
  protected readonly label = computed(() => humanize(this.status()));
}

@Component({
  selector: 'ip-priority-badge',
  template: `@if (priority()) { <span class="badge rounded-pill" [class]="cls()">{{ priority() }}</span> }`,
})
export class PriorityBadge {
  readonly priority = input<Priority | null>(null);
  protected readonly cls = computed(() => priorityClass(this.priority()));
}

/** Read-only lifecycle timeline. */
@Component({
  selector: 'ip-timeline',
  imports: [DatePipe, StatusBadge],
  template: `
    <ol class="list-unstyled timeline mb-0">
      @for (h of items(); track $index) {
        <li class="mb-2">
          <ip-status-badge [status]="h.toStatus" />
          <small class="text-body-secondary ms-1">{{ h.occurredAt | date: 'medium' }} · {{ humanize(h.actorRole) }}</small>
          @if (h.note) { <div class="small">{{ h.note }}</div> }
        </li>
      }
    </ol>`,
})
export class Timeline {
  readonly items = input.required<{ toStatus: ComplaintStatus; actorRole: string; note: string | null; occurredAt: string }[]>();
  protected readonly humanize = humanize;
}

@Component({
  selector: 'ip-alert',
  template: `@if (message()) { <div class="alert" [class]="'alert-' + kind()" role="alert">{{ message() }}</div> }`,
})
export class Alert {
  readonly message = input<string | null>(null);
  readonly kind = input<'danger' | 'success' | 'info' | 'warning'>('danger');
}

@Component({
  selector: 'ip-spinner',
  template: `<div class="d-flex align-items-center gap-2 text-body-secondary py-3" role="status">
    <span class="spinner-border spinner-border-sm"></span><span>{{ label() }}</span></div>`,
})
export class Spinner {
  readonly label = input('Loading…');
}
