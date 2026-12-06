import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CitizenApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { CitizenComplaintDetail } from '../../core/models';
import { MapView } from '../../shared/map-view';
import { SecureImage } from '../../shared/secure-image';
import { Alert, PriorityBadge, Spinner, StatusBadge, Timeline, humanize } from '../../shared/ui';
import { validatePhoto } from './new-complaint';

@Component({
  selector: 'ip-citizen-complaint',
  imports: [DatePipe, FormsModule, RouterLink, StatusBadge, PriorityBadge, Timeline, Alert, Spinner, SecureImage, MapView],
  template: `
    <p><a routerLink="/citizen">&larr; My complaints</a></p>
    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />
    @if (c(); as c) {
      <div class="d-flex flex-wrap align-items-center gap-2 mb-1">
        <h1 class="h3 mb-0">{{ c.title }}</h1>
        <ip-status-badge [status]="c.status" /> <ip-priority-badge [priority]="c.priority" />
      </div>
      <p class="text-body-secondary">{{ c.complaintNumber }} · {{ c.category }} · {{ c.ward }} · handled by {{ c.department }}</p>

      <div class="row g-4">
        <div class="col-lg-7">
          <div class="card mb-3"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Description</h2>
            <p class="mb-2" style="white-space: pre-wrap">{{ c.description }}</p>
            @if (c.addressText) { <p class="small mb-1"><strong>Address:</strong> {{ c.addressText }}</p> }
            <p class="small mb-0"><strong>Reported:</strong> {{ c.createdAt | date: 'medium' }}
              @if (c.dueAt && c.status !== 'Resolved' && c.status !== 'Rejected') { · <strong>Target resolution:</strong> {{ c.dueAt | date: 'mediumDate' }} }
              @if (c.resolvedAt) { · <strong>Resolved:</strong> {{ c.resolvedAt | date: 'medium' }} }
            </p>
            @if (c.rejectionReason) { <div class="alert alert-secondary mt-3 mb-0"><strong>Rejected:</strong> {{ c.rejectionReason }}</div> }
            @if (c.hasWorkerAssigned) { <p class="small text-body-secondary mt-2 mb-0">A municipal field worker has been assigned to this issue.</p> }
          </div></div>

          <div class="card mb-3"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Photos</h2>
            <div class="row g-2">
              @for (p of c.photos; track p.id) {
                <div class="col-6 col-md-4"><ip-secure-image [url]="p.url" [alt]="p.kind + ' photo'" />
                  <small class="text-body-secondary">{{ p.kind === 'Report' ? 'Your photo' : p.kind + ' work' }}</small></div>
              } @empty { <p class="text-body-secondary small mb-0">No photos.</p> }
            </div>
            @if (c.canUploadPhotos && c.photos.length < 5) {
              <label class="form-label mt-3" for="morePhotos">Add a photo</label>
              <input id="morePhotos" class="form-control" type="file" accept="image/jpeg,image/png,image/webp" (change)="upload($event)" [disabled]="busy()" />
            }
          </div></div>

          @if (c.status === 'Resolved' || c.reopenRequests.length > 0) {
            <div class="card mb-3"><div class="card-body">
              <h2 class="h6 text-uppercase text-body-secondary">Reopening</h2>
              @for (r of c.reopenRequests; track r.id) {
                <div class="border rounded p-2 mb-2 small">
                  <strong>{{ r.status }}</strong> · requested {{ r.createdAt | date: 'medium' }}<br />{{ r.reason }}
                  @if (r.decisionNote) { <div class="text-body-secondary">Officer note: {{ r.decisionNote }}</div> }
                </div>
              }
              @if (c.canRequestReopen) {
                <label class="form-label" for="reason">Not fixed? Tell us why (within 14 days of resolution)</label>
                <textarea id="reason" class="form-control mb-2" rows="3" [(ngModel)]="reopenReason" maxlength="1000"></textarea>
                <button class="btn btn-warning" type="button" (click)="requestReopen()" [disabled]="busy() || reopenReason.trim().length < 10">Request reopening</button>
              } @else if (c.status === 'Resolved') {
                <p class="small text-body-secondary mb-0">Reopening is no longer available for this complaint (window closed, limit reached or a request is pending).</p>
              }
            </div></div>
          }
        </div>

        <div class="col-lg-5">
          <div class="card mb-3"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Location</h2>
            <ip-map-view [points]="mapPoints()" height="240px" ariaLabel="Complaint location" />
          </div></div>
          @if (c.officerCalls.length) {
            <div class="card mb-3"><div class="card-body">
              <h2 class="h6 text-uppercase text-body-secondary">Calls from the municipality</h2>
              <ul class="list-unstyled small mb-0">
                @for (k of c.officerCalls; track $index) {
                  <li>{{ k.calledAt | date: 'medium' }} · {{ humanize(k.outcome) }}</li>
                }
              </ul>
            </div></div>
          }
          <div class="card"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Progress</h2>
            <ip-timeline [items]="c.history" />
          </div></div>
        </div>
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class CitizenComplaintPage {
  private readonly api = inject(CitizenApi);
  protected readonly humanize = humanize;
  readonly id = input.required<string>();
  protected readonly c = signal<CitizenComplaintDetail | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>((inject(Router).currentNavigation()?.extras.state?.['notice'] as string) ?? null);
  protected readonly busy = signal(false);
  protected reopenReason = '';
  protected readonly mapPoints = computed(() => {
    const c = this.c();
    return c ? [{ latitude: c.latitude, longitude: c.longitude, status: c.status, label: c.complaintNumber }] : [];
  });

  constructor() {
    effect(() => { void this.load(this.id()); });
  }

  private async load(id: string): Promise<void> {
    try { this.c.set(await firstValueFrom(this.api.get(id))); }
    catch (e) { this.error.set(errorMessage(e)); }
  }

  protected async upload(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const invalid = validatePhoto(file);
    if (invalid) { this.error.set(invalid); return; }
    await this.run(() => firstValueFrom(this.api.uploadPhoto(this.id(), file)), 'Photo uploaded.');
  }

  protected async requestReopen(): Promise<void> {
    await this.run(() => firstValueFrom(this.api.requestReopen(this.id(), this.reopenReason.trim())), 'Reopening requested. An officer will review it.');
    this.reopenReason = '';
  }

  private async run(action: () => Promise<unknown>, success: string): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      await action();
      this.notice.set(success);
      await this.load(this.id());
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
