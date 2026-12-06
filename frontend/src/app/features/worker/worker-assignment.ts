import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { WorkerApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { WorkerAssignmentDetail } from '../../core/models';
import { MapView } from '../../shared/map-view';
import { SecureImage } from '../../shared/secure-image';
import { Alert, PriorityBadge, Spinner, StatusBadge } from '../../shared/ui';
import { validatePhoto } from '../citizen/new-complaint';

@Component({
  selector: 'ip-worker-assignment',
  imports: [DatePipe, FormsModule, RouterLink, StatusBadge, PriorityBadge, Alert, Spinner, SecureImage, MapView],
  template: `
    <p><a routerLink="/worker">&larr; My assignments</a></p>
    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />
    @if (a(); as a) {
      <div class="d-flex flex-wrap align-items-center gap-2 mb-1">
        <h1 class="h3 mb-0">{{ a.title }}</h1>
        <ip-status-badge [status]="a.status" /> <ip-priority-badge [priority]="a.priority" />
        @if (a.isOverdue) { <span class="badge text-bg-danger">Overdue</span> }
      </div>
      <p class="text-body-secondary">{{ a.complaintNumber }} · {{ a.category }} · {{ a.ward }} · assigned {{ a.assignedAt | date: 'medium' }}
        @if (a.dueAt) { · due {{ a.dueAt | date: 'medium' }} }</p>

      <div class="row g-4">
        <div class="col-lg-7">
          <div class="card mb-3"><div class="card-body">
            <p style="white-space: pre-wrap">{{ a.description }}</p>
            @if (a.addressText) { <p class="small mb-1"><strong>Address:</strong> {{ a.addressText }}</p> }
            @if (a.officerNote) { <div class="alert alert-info small mb-2"><strong>Officer instructions:</strong> {{ a.officerNote }}</div> }
            @if (a.reviewNote && a.returnCount) { <div class="alert alert-warning small mb-0"><strong>Returned for rework ({{ a.returnCount }}×):</strong> {{ a.reviewNote }}</div> }
          </div></div>

          <div class="card mb-3 border-primary"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Next step</h2>
            @switch (a.status) {
              @case ('Pending') {
                <p class="small">Accept this assignment or decline it with a reason (it will go back to the officer).</p>
                <button class="btn btn-success me-2" (click)="act(api.accept(a.assignmentId), 'Assignment accepted.')" [disabled]="busy()">Accept</button>
                <div class="mt-3">
                  <label class="form-label small" for="dr">Decline reason</label>
                  <textarea id="dr" class="form-control mb-2" rows="2" [(ngModel)]="text" maxlength="500"></textarea>
                  <button class="btn btn-outline-danger" (click)="act(api.decline(a.assignmentId, text.trim()), 'Assignment declined.')" [disabled]="busy() || text.trim().length < 5">Decline</button>
                </div>
              }
              @case ('Accepted') {
                <p class="small">Upload a "before" photo when you arrive (recommended), then start work.</p>
                <button class="btn btn-primary" (click)="act(api.start(a.assignmentId), 'Work started.')" [disabled]="busy()">Start work</button>
              }
              @case ('InProgress') {
                <p class="small">An "after" photo is required before submitting for review.</p>
                <label class="form-label small" for="sn">Completion note (optional)</label>
                <textarea id="sn" class="form-control mb-2" rows="2" [(ngModel)]="text" maxlength="1000"></textarea>
                <button class="btn btn-success" (click)="act(api.submit(a.assignmentId, text.trim() || null), 'Submitted for officer review.')" [disabled]="busy() || !hasAfter()">Submit for review</button>
                @if (!hasAfter()) { <div class="form-text">Upload an after photo first.</div> }
              }
              @case ('Submitted') { <p class="small mb-0">Waiting for officer review.</p> }
              @case ('Completed') { <p class="small mb-0">Approved — thank you. This assignment is complete.</p> }
              @default { <p class="small mb-0">This assignment is {{ a.status.toLowerCase() }}; no further action.</p> }
            }
          </div></div>

          <div class="card mb-3"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Photos</h2>
            <div class="row g-2 mb-2">
              @for (p of a.photos; track p.id) {
                <div class="col-6 col-md-4"><ip-secure-image [url]="p.url" [alt]="p.kind + ' photo'" /><small>{{ p.kind }}</small></div>
              } @empty { <p class="small text-body-secondary">No photos.</p> }
            </div>
            @if (canWork()) {
              <div class="row g-2">
                <div class="col-sm-6"><label class="form-label small" for="bp">Upload before photo</label>
                  <input id="bp" type="file" class="form-control form-control-sm" accept="image/jpeg,image/png,image/webp" (change)="upload($event, 'Before')" [disabled]="busy()" /></div>
                <div class="col-sm-6"><label class="form-label small" for="ap">Upload after photo</label>
                  <input id="ap" type="file" class="form-control form-control-sm" accept="image/jpeg,image/png,image/webp" (change)="upload($event, 'After')" [disabled]="busy()" /></div>
              </div>
            }
          </div></div>

          <div class="card mb-3"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Work log</h2>
            <ul class="list-unstyled small">
              @for (l of a.workLogs; track l.id) { <li class="mb-1"><span class="text-body-secondary">{{ l.createdAt | date: 'short' }}</span> — {{ l.note }}</li> }
              @empty { <li class="text-body-secondary">No entries.</li> }
            </ul>
            @if (canWork()) {
              <div class="input-group">
                <input class="form-control" [(ngModel)]="log" maxlength="1000" placeholder="Add a progress note" aria-label="Work log note" />
                <button class="btn btn-outline-primary" (click)="addLog()" [disabled]="busy() || log.trim().length < 2">Add</button>
              </div>
            }
          </div></div>
        </div>
        <div class="col-lg-5">
          <div class="card"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Location</h2>
            <ip-map-view [points]="mapPoints()" height="320px" ariaLabel="Work location" />
            <a class="small" target="_blank" rel="noopener" [href]="'https://www.openstreetmap.org/?mlat=' + a.latitude + '&mlon=' + a.longitude + '#map=18/' + a.latitude + '/' + a.longitude">Open in OpenStreetMap</a>
          </div></div>
        </div>
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class WorkerAssignmentPage {
  protected readonly api = inject(WorkerApi);
  readonly id = input.required<string>();
  protected readonly a = signal<WorkerAssignmentDetail | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected text = '';
  protected log = '';
  protected readonly canWork = computed(() => ['Accepted', 'InProgress'].includes(this.a()?.status ?? ''));
  protected readonly hasAfter = computed(() => !!this.a()?.photos.some(p => p.kind === 'After'));
  protected readonly mapPoints = computed(() => {
    const a = this.a();
    return a ? [{ latitude: a.latitude, longitude: a.longitude, status: a.complaintStatus, label: a.complaintNumber }] : [];
  });

  constructor() {
    effect(() => { void this.load(this.id()); });
  }

  private async load(id: string): Promise<void> {
    try { this.a.set(await firstValueFrom(this.api.get(id))); }
    catch (e) { this.error.set(errorMessage(e)); }
  }

  protected async upload(event: Event, kind: 'Before' | 'After'): Promise<void> {
    const el = event.target as HTMLInputElement;
    const file = el.files?.[0];
    el.value = '';
    if (!file) return;
    const invalid = validatePhoto(file);
    if (invalid) { this.error.set(invalid); return; }
    await this.act(this.api.uploadPhoto(this.id(), kind, file), `${kind} photo uploaded.`);
  }

  protected async addLog(): Promise<void> {
    await this.act(this.api.addLog(this.id(), this.log.trim()), 'Note added.');
    if (!this.error()) this.log = '';
  }

  protected async act(request: Observable<unknown>, success: string): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      await firstValueFrom(request, { defaultValue: undefined });
      this.notice.set(success);
      this.text = '';
      await this.load(this.id());
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
