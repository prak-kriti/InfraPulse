import { DatePipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { WorkerApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { WorkerAssignmentSummary } from '../../core/models';
import { Alert, PriorityBadge, Spinner, StatusBadge } from '../../shared/ui';

@Component({
  selector: 'ip-worker-assignments',
  imports: [DatePipe, FormsModule, RouterLink, StatusBadge, PriorityBadge, Alert, Spinner],
  template: `
    <div class="d-flex justify-content-between align-items-center mb-3">
      <h1 class="h3 mb-0">My assignments</h1>
      <div class="form-check form-switch">
        <input class="form-check-input" type="checkbox" id="active" [ngModel]="activeOnly()" (ngModelChange)="activeOnly.set($event)" />
        <label class="form-check-label" for="active">Active only</label>
      </div>
    </div>
    <ip-alert [message]="error()" />
    @if (items(); as list) {
      <div class="row g-3">
        @for (a of list; track a.assignmentId) {
          <div class="col-md-6 col-xl-4">
            <a class="card h-100 text-decoration-none text-body" [class.border-danger]="a.isOverdue" [routerLink]="['/worker/assignments', a.assignmentId]">
              <div class="card-body">
                <div class="d-flex justify-content-between mb-1">
                  <small class="text-body-secondary">{{ a.complaintNumber }}</small>
                  <ip-status-badge [status]="a.status" />
                </div>
                <div class="fw-semibold">{{ a.title }}</div>
                <small class="text-body-secondary">{{ a.category }} · {{ a.ward }}</small>
                <div class="mt-2 d-flex justify-content-between align-items-center">
                  <ip-priority-badge [priority]="a.priority" />
                  <small [class.text-danger]="a.isOverdue">
                    @if (a.dueAt) { Due {{ a.dueAt | date: 'mediumDate' }} } @if (a.isOverdue) { (overdue) }
                  </small>
                </div>
              </div>
            </a>
          </div>
        } @empty {
          <p class="text-body-secondary">No {{ activeOnly() ? 'active ' : '' }}assignments.</p>
        }
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class WorkerAssignmentsPage {
  private readonly api = inject(WorkerApi);
  protected readonly activeOnly = signal(true);
  protected readonly items = signal<WorkerAssignmentSummary[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(onCleanup => {
      const sub = this.api.list(this.activeOnly()).subscribe({
        next: r => { this.items.set(r); this.error.set(null); },
        error: e => this.error.set(errorMessage(e)),
      });
      onCleanup(() => sub.unsubscribe());
    });
  }
}
