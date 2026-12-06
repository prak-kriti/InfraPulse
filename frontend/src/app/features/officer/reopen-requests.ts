import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { OfficerApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { ReopenRequest } from '../../core/models';
import { Alert, Spinner } from '../../shared/ui';

@Component({
  selector: 'ip-reopen-requests',
  imports: [DatePipe, FormsModule, RouterLink, Alert, Spinner],
  template: `
    <p><a routerLink="/officer">&larr; Department queue</a></p>
    <div class="d-flex justify-content-between align-items-center mb-3">
      <h1 class="h3 mb-0">Citizen reopen requests</h1>
      <div class="form-check form-switch">
        <input class="form-check-input" type="checkbox" id="all" [ngModel]="showAll()" (ngModelChange)="showAll.set($event); load()" />
        <label class="form-check-label" for="all">Include decided</label>
      </div>
    </div>
    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />
    @if (items(); as list) {
      @for (r of list; track r.id) {
        <div class="card mb-2"><div class="card-body">
          <div class="d-flex justify-content-between flex-wrap">
            <a [routerLink]="['/officer/complaints', r.complaintId]" class="fw-semibold">{{ r.complaintNumber }}</a>
            <span class="badge" [class]="r.status === 'Pending' ? 'text-bg-warning' : r.status === 'Approved' ? 'text-bg-success' : 'text-bg-secondary'">{{ r.status }}</span>
          </div>
          <p class="small text-body-secondary mb-1">Requested {{ r.createdAt | date: 'medium' }}</p>
          <p class="mb-2">{{ r.reason }}</p>
          @if (r.status === 'Pending') {
            <input class="form-control form-control-sm mb-2" [(ngModel)]="notes[r.id]" placeholder="Decision note (required to reject)" maxlength="500"
                   [attr.aria-label]="'Decision note for ' + r.complaintNumber" />
            <div class="d-flex gap-2">
              <button class="btn btn-sm btn-warning" (click)="decide(r, true)" [disabled]="busy()">Approve &amp; reopen</button>
              <button class="btn btn-sm btn-outline-secondary" (click)="decide(r, false)" [disabled]="busy() || !(notes[r.id] || '').trim()">Reject</button>
            </div>
          } @else if (r.decisionNote) {
            <p class="small mb-0">Decision ({{ r.decidedAt | date: 'short' }}): {{ r.decisionNote }}</p>
          }
        </div></div>
      } @empty {
        <p class="text-body-secondary">No {{ showAll() ? '' : 'pending ' }}reopen requests.</p>
      }
    } @else if (!error()) { <ip-spinner /> }`,
})
export class ReopenRequestsPage {
  private readonly api = inject(OfficerApi);
  protected readonly items = signal<ReopenRequest[] | null>(null);
  protected readonly showAll = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected notes: Record<string, string> = {};

  constructor() { void this.load(); }

  protected async load(): Promise<void> {
    try { this.items.set(await firstValueFrom(this.api.reopenRequests(this.showAll() ? null : 'Pending'))); }
    catch (e) { this.error.set(errorMessage(e)); }
  }

  protected async decide(r: ReopenRequest, approve: boolean): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      await firstValueFrom(this.api.decide(r.id, approve, (this.notes[r.id] ?? '').trim() || null), { defaultValue: undefined });
      this.notice.set(`${r.complaintNumber}: request ${approve ? 'approved — complaint reopened' : 'rejected'}.`);
      await this.load();
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
