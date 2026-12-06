import { DatePipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { AuditEvent, PagedResult } from '../../core/models';
import { Alert, Spinner } from '../../shared/ui';

@Component({
  selector: 'ip-admin-audit',
  imports: [DatePipe, FormsModule, Alert, Spinner],
  template: `
    <h1 class="h3">Audit trail</h1>
    <p class="small text-body-secondary">Security and workflow events. Records hold identifiers only — no complaint text or personal details.</p>
    <form class="row g-2 mb-2" (ngSubmit)="apply()">
      <div class="col-md-4"><input class="form-control form-control-sm" name="et" [(ngModel)]="eventType" placeholder="Event type (e.g. auth.login.failed)" aria-label="Event type" /></div>
      <div class="col-md-3"><input class="form-control form-control-sm" name="en" [(ngModel)]="entityType" placeholder="Entity type (e.g. Complaint)" aria-label="Entity type" /></div>
      <div class="col-md-2"><button class="btn btn-sm btn-outline-primary" type="submit">Filter</button></div>
    </form>
    <ip-alert [message]="error()" />
    @if (result(); as r) {
      <div class="table-responsive"><table class="table table-sm small align-middle">
        <thead><tr><th>Time</th><th>Event</th><th>Actor</th><th>Entity</th><th>Details</th></tr></thead>
        <tbody>
          @for (a of r.items; track a.id) {
            <tr>
              <td class="text-nowrap">{{ a.occurredAt | date: 'medium' }}</td>
              <td><code>{{ a.eventType }}</code></td>
              <td>{{ a.actorRole ?? '—' }} <span class="text-body-secondary font-monospace">{{ short(a.actorId) }}</span></td>
              <td>{{ a.entityType ?? '' }} <span class="text-body-secondary font-monospace">{{ short(a.entityId) }}</span></td>
              <td class="font-monospace text-break" style="max-width: 24rem">{{ a.details }}</td>
            </tr>
          } @empty { <tr><td colspan="5" class="text-center text-body-secondary">No events.</td></tr> }
        </tbody>
      </table></div>
      <div class="d-flex justify-content-between small">
        <span>{{ r.totalCount }} event(s)</span>
        <span class="btn-group">
          <button class="btn btn-sm btn-outline-secondary" [disabled]="page() <= 1" (click)="page.set(page() - 1)">Newer</button>
          <button class="btn btn-sm btn-outline-secondary" [disabled]="page() * r.pageSize >= r.totalCount" (click)="page.set(page() + 1)">Older</button>
        </span>
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class AdminAuditPage {
  private readonly api = inject(AdminApi);
  protected readonly page = signal(1);
  private readonly filter = signal<{ eventType: string | null; entityType: string | null }>({ eventType: null, entityType: null });
  protected readonly result = signal<PagedResult<AuditEvent> | null>(null);
  protected readonly error = signal<string | null>(null);
  protected eventType = '';
  protected entityType = '';

  constructor() {
    effect(onCleanup => {
      const sub = this.api.audit({ ...this.filter(), page: this.page(), pageSize: 50 }).subscribe({
        next: r => { this.result.set(r); this.error.set(null); },
        error: e => this.error.set(errorMessage(e)),
      });
      onCleanup(() => sub.unsubscribe());
    });
  }

  protected apply(): void {
    this.page.set(1);
    this.filter.set({ eventType: this.eventType.trim() || null, entityType: this.entityType.trim() || null });
  }

  protected short(id: string | null): string { return id ? (id.length > 12 ? id.slice(0, 8) + '…' : id) : ''; }
}
