import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { AdminApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { ResolutionPolicy } from '../../core/models';
import { Alert, PriorityBadge, Spinner } from '../../shared/ui';

@Component({
  selector: 'ip-admin-policies',
  imports: [FormsModule, Alert, Spinner, PriorityBadge],
  template: `
    <h1 class="h3">Resolution policies</h1>
    <p class="small text-body-secondary">Target resolution time per priority. A complaint's due date is set when it is verified or reprioritised; changes here apply to future decisions only.</p>
    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />
    @if (policies(); as list) {
      <div class="card" style="max-width: 32rem"><div class="card-body">
        @for (p of list; track p.priority) {
          <div class="row g-2 align-items-center mb-2">
            <div class="col-4"><ip-priority-badge [priority]="p.priority" /></div>
            <div class="col-5"><div class="input-group input-group-sm">
              <input type="number" min="1" max="8760" class="form-control" [(ngModel)]="p.resolutionHours" [attr.aria-label]="p.priority + ' hours'" />
              <span class="input-group-text">hours</span></div></div>
            <div class="col-3 small text-body-secondary">≈ {{ (p.resolutionHours / 24).toFixed(1) }} days</div>
          </div>
        }
        <button class="btn btn-primary btn-sm mt-2" (click)="save(list)" [disabled]="busy()">Save policies</button>
      </div></div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class AdminPoliciesPage {
  private readonly api = inject(AdminApi);
  protected readonly policies = signal<ResolutionPolicy[] | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);

  constructor() {
    this.api.policies().subscribe({ next: p => this.policies.set(p.map(x => ({ ...x }))), error: e => this.error.set(errorMessage(e)) });
  }

  protected async save(list: ResolutionPolicy[]): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      const saved = await firstValueFrom(this.api.savePolicies(list.map(p => ({ priority: p.priority, resolutionHours: Math.round(+p.resolutionHours) }))));
      this.policies.set(saved.map(x => ({ ...x })));
      this.notice.set('Policies saved.');
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
