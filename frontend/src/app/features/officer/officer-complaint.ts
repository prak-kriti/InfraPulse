import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { LookupApi, OfficerApi } from '../../core/api.service';
import { toApiError } from '../../core/errors';
import { CALL_OUTCOMES, CallOutcome, EligibleWorker, OfficerComplaintDetail, PRIORITIES, Priority } from '../../core/models';
import { MapView } from '../../shared/map-view';
import { SecureImage } from '../../shared/secure-image';
import { Alert, PriorityBadge, Spinner, StatusBadge, Timeline, humanize } from '../../shared/ui';

@Component({
  selector: 'ip-officer-complaint',
  imports: [DatePipe, FormsModule, RouterLink, StatusBadge, PriorityBadge, Timeline, Alert, Spinner, SecureImage, MapView],
  template: `
    <p><a routerLink="/officer">&larr; Department queue</a></p>
    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />
    @if (conflict()) {
      <div class="alert alert-warning d-flex justify-content-between align-items-center">
        <span>Someone else changed this complaint while you were working. The latest version has been loaded — please review and retry.</span>
      </div>
    }
    @if (c(); as c) {
      <div class="d-flex flex-wrap align-items-center gap-2 mb-1">
        <h1 class="h3 mb-0">{{ c.title }}</h1>
        <ip-status-badge [status]="c.status" /> <ip-priority-badge [priority]="c.priority" />
        @if (c.isOverdue) { <span class="badge text-bg-danger">Overdue</span> }
      </div>
      <p class="text-body-secondary">{{ c.complaintNumber }} · {{ c.category }} · {{ c.ward }} · {{ c.department }} · reported by {{ c.citizenName }}
        {{ c.createdAt | date: 'medium' }} @if (c.dueAt) { · due {{ c.dueAt | date: 'medium' }} }</p>

      <div class="row g-4">
        <div class="col-lg-7">
          <div class="card mb-3"><div class="card-body">
            <p style="white-space: pre-wrap">{{ c.description }}</p>
            @if (c.addressText) { <p class="small mb-1"><strong>Address:</strong> {{ c.addressText }}</p> }
            @if (c.rejectionReason) { <div class="alert alert-secondary mb-0"><strong>Rejected:</strong> {{ c.rejectionReason }}</div> }
            @if (c.reopenCount) { <p class="small mb-0">Reopened {{ c.reopenCount }} time(s).</p> }
          </div></div>

          <!-- Actions -->
          <div class="card mb-3 border-primary"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Actions</h2>
            @switch (c.status) {
              @case ('Submitted') {
                <div class="row g-2 align-items-end mb-3">
                  <div class="col-sm-5"><label class="form-label small" for="vp">Priority</label>
                    <select id="vp" class="form-select" [(ngModel)]="priority">
                      @for (p of priorities; track p) { <option [value]="p">{{ p }}</option> }
                    </select></div>
                  <div class="col-sm-4"><button class="btn btn-success w-100" (click)="act(api.verify(c.id, priority, c.rowVersion), 'Complaint verified.')" [disabled]="busy()">Verify</button></div>
                </div>
                <label class="form-label small" for="rr">Reject with reason</label>
                <textarea id="rr" class="form-control mb-2" rows="2" [(ngModel)]="reason" maxlength="500"></textarea>
                <button class="btn btn-outline-danger" (click)="act(api.reject(c.id, reason.trim(), c.rowVersion), 'Complaint rejected.')" [disabled]="busy() || reason.trim().length < 5">Reject</button>
              }
              @case ('PendingReview') {
                <p class="small">The field worker has submitted the work for review. Check the before/after photos and work log below.</p>
                <label class="form-label small" for="rn">Review note</label>
                <textarea id="rn" class="form-control mb-2" rows="2" [(ngModel)]="reason" maxlength="500"></textarea>
                <div class="d-flex gap-2">
                  <button class="btn btn-success" (click)="act(api.review(c.id, true, reason.trim() || null, c.rowVersion), 'Work approved; complaint resolved.')" [disabled]="busy()">Approve &amp; resolve</button>
                  <button class="btn btn-outline-warning" (click)="act(api.review(c.id, false, reason.trim(), c.rowVersion), 'Work returned to the worker.')" [disabled]="busy() || reason.trim().length < 5">Return for rework</button>
                </div>
              }
              @case ('Resolved') {
                <label class="form-label small" for="ro">Reopen (officer-initiated) — reason</label>
                <textarea id="ro" class="form-control mb-2" rows="2" [(ngModel)]="reason" maxlength="500"></textarea>
                <button class="btn btn-outline-warning" (click)="act(api.reopen(c.id, reason.trim(), c.rowVersion), 'Complaint reopened.')" [disabled]="busy() || reason.trim().length < 5">Reopen</button>
              }
              @case ('Rejected') { <p class="small text-body-secondary mb-0">Rejected complaints are closed.</p> }
            }

            @if (canAssign()) {
              <hr />
              <h3 class="h6">{{ activeAssignment() ? 'Reassign' : 'Assign' }} field worker</h3>
              <div class="row g-2 align-items-end">
                <div class="col-sm-6"><label class="form-label small" for="w">Worker (active workload)</label>
                  <select id="w" class="form-select" [(ngModel)]="workerId">
                    <option value="" disabled>Select…</option>
                    @for (w of workers(); track w.id) { <option [value]="w.id">{{ w.fullName }} ({{ w.activeAssignments }})</option> }
                  </select></div>
                <div class="col-sm-6"><label class="form-label small" for="an">Instructions (optional)</label>
                  <input id="an" class="form-control" [(ngModel)]="note" maxlength="500" /></div>
              </div>
              <button class="btn btn-primary mt-2" (click)="act(api.assign(c.id, workerId, note.trim() || null, c.rowVersion), 'Worker assigned.')" [disabled]="busy() || !workerId">
                {{ activeAssignment() ? 'Reassign' : 'Assign' }}</button>
            }

            @if (canEditMeta()) {
              <hr />
              <div class="row g-2 align-items-end">
                <div class="col-sm-4"><label class="form-label small" for="cp">Change priority</label>
                  <select id="cp" class="form-select form-select-sm" [(ngModel)]="priority">
                    @for (p of priorities; track p) { <option [value]="p">{{ p }}</option> }
                  </select></div>
                <div class="col-sm-2"><button class="btn btn-sm btn-outline-secondary w-100" (click)="act(api.priority(c.id, priority, c.rowVersion), 'Priority updated.')" [disabled]="busy() || priority === c.priority">Save</button></div>
                <div class="col-sm-4"><label class="form-label small" for="cd">Transfer to department</label>
                  <select id="cd" class="form-select form-select-sm" [(ngModel)]="departmentId">
                    @for (d of lookups()?.departments ?? []; track d.id) { <option [ngValue]="d.id">{{ d.name }}</option> }
                  </select></div>
                <div class="col-sm-2"><button class="btn btn-sm btn-outline-secondary w-100" (click)="transfer(c)" [disabled]="busy() || departmentId === c.departmentId">Transfer</button></div>
              </div>
            }
          </div></div>

          <div class="card mb-3"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Photos</h2>
            <div class="row g-2">
              @for (p of c.photos; track p.id) {
                <div class="col-6 col-md-4"><ip-secure-image [url]="p.url" [alt]="p.kind + ' photo'" /><small>{{ p.kind }} · {{ p.uploadedAt | date: 'short' }}</small></div>
              } @empty { <p class="small text-body-secondary mb-0">No photos.</p> }
            </div>
          </div></div>

          <div class="card mb-3"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Assignments</h2>
            @for (a of c.assignments; track a.id) {
              <div class="border rounded p-2 mb-2 small">
                <div class="d-flex justify-content-between"><strong>{{ a.workerName }}</strong> <ip-status-badge [status]="a.status" /></div>
                <div class="text-body-secondary">Assigned {{ a.assignedAt | date: 'short' }}
                  @if (a.startedAt) { · started {{ a.startedAt | date: 'short' }} } @if (a.submittedAt) { · submitted {{ a.submittedAt | date: 'short' }} }
                  @if (a.returnCount) { · returned {{ a.returnCount }}× }</div>
                @if (a.officerNote) { <div>Instructions: {{ a.officerNote }}</div> }
                @if (a.declineReason) { <div class="text-danger">Declined: {{ a.declineReason }}</div> }
                @if (a.submissionNote) { <div>Worker note: {{ a.submissionNote }}</div> }
                @if (a.reviewNote) { <div>Review: {{ a.reviewNote }}</div> }
                @if (a.workLogs.length) {
                  <ul class="mb-0 mt-1">@for (l of a.workLogs; track l.id) { <li>{{ l.createdAt | date: 'short' }} — {{ l.note }}</li> }</ul>
                }
              </div>
            } @empty { <p class="small text-body-secondary mb-0">Not assigned yet.</p> }
          </div></div>
        </div>

        <div class="col-lg-5">
          <!-- Citizen contact (handling officer only) -->
          <div class="card mb-3" [class.border-success]="c.canLogCalls && !!c.handlingOfficerId"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">Citizen contact</h2>
            <p class="small mb-2"><strong>Handling officer:</strong>
              {{ c.handlingOfficerName ?? 'Not routed yet (any officer of the department may call)' }}</p>
            @if (c.canLogCalls) {
              @if (c.citizenPhone; as phone) {
                <div class="d-flex align-items-center gap-2 mb-3">
                  <span class="font-monospace">{{ phone }}</span>
                  <a class="btn btn-success btn-sm" [href]="'tel:' + telHref(phone)" [attr.aria-label]="'Call ' + c.citizenName">📞 Call</a>
                </div>
              } @else {
                <p class="small text-body-secondary">The citizen did not give a phone number.</p>
              }
              <div class="row g-2 align-items-end">
                <div class="col-sm-5"><label class="form-label small mb-1" for="co">Call outcome</label>
                  <select id="co" class="form-select form-select-sm" [(ngModel)]="callOutcome">
                    @for (o of outcomes; track o) { <option [value]="o">{{ humanize(o) }}</option> }
                  </select></div>
                <div class="col-sm-7"><label class="form-label small mb-1" for="cn">What was discussed (internal)</label>
                  <input id="cn" class="form-control form-control-sm" [(ngModel)]="callNotes" maxlength="1000" placeholder="e.g. confirmed exact spot" /></div>
              </div>
              <button class="btn btn-outline-success btn-sm mt-2" (click)="logCall(c.id)" [disabled]="busy()">Log call</button>
              <p class="small text-body-secondary mt-2 mb-0">The citizen sees only the date and outcome of the call, never your notes.</p>
            } @else {
              <p class="small text-body-secondary mb-0">This ticket is routed to another officer, so the citizen's phone number is hidden.</p>
            }
            @if (c.calls.length) {
              <ul class="list-unstyled small mt-3 mb-0">
                @for (k of c.calls; track k.id) {
                  <li class="border-top pt-1 mt-1"><strong>{{ humanize(k.outcome) }}</strong> · {{ k.calledAt | date: 'short' }} · {{ k.officerName }}
                    @if (k.notes) { <div class="text-body-secondary">{{ k.notes }}</div> }</li>
                }
              </ul>
            }
          </div></div>

          <div class="card mb-3"><div class="card-body">
            <ip-map-view [points]="mapPoints()" height="240px" ariaLabel="Complaint location" />
          </div></div>
          @if (c.reopenRequests.length) {
            <div class="card mb-3"><div class="card-body">
              <h2 class="h6 text-uppercase text-body-secondary">Citizen reopen requests</h2>
              @for (r of c.reopenRequests; track r.id) {
                <div class="small border rounded p-2 mb-2"><strong>{{ r.status }}</strong> · {{ r.createdAt | date: 'short' }}<br />{{ r.reason }}
                  @if (r.status === 'Pending') { <div><a routerLink="/officer/reopen-requests">Decide in reopen requests</a></div> }</div>
              }
            </div></div>
          }
          <div class="card"><div class="card-body">
            <h2 class="h6 text-uppercase text-body-secondary">History</h2>
            <ip-timeline [items]="c.history" />
          </div></div>
        </div>
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class OfficerComplaintPage {
  protected readonly api = inject(OfficerApi);
  protected readonly lookups = toSignal(inject(LookupApi).lookups());
  readonly id = input.required<string>();
  protected readonly priorities = PRIORITIES;
  protected readonly outcomes = CALL_OUTCOMES;
  protected readonly humanize = humanize;
  protected callOutcome: CallOutcome = 'Answered';
  protected callNotes = '';
  protected readonly c = signal<OfficerComplaintDetail | null>(null);
  protected readonly workers = signal<EligibleWorker[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly conflict = signal(false);
  protected priority: Priority = 'Medium';
  protected departmentId = 0;
  protected reason = '';
  protected note = '';
  protected workerId = '';

  protected readonly activeAssignment = computed(() =>
    this.c()?.assignments.find(a => ['Pending', 'Accepted', 'InProgress', 'Submitted'].includes(a.status)) ?? null);
  protected readonly canAssign = computed(() => ['Verified', 'Assigned', 'InProgress', 'Reopened'].includes(this.c()?.status ?? ''));
  protected readonly canEditMeta = computed(() => !['Resolved', 'Rejected'].includes(this.c()?.status ?? 'Resolved'));
  protected readonly mapPoints = computed(() => {
    const c = this.c();
    return c ? [{ latitude: c.latitude, longitude: c.longitude, status: c.status, label: c.complaintNumber }] : [];
  });

  constructor() {
    effect(() => { void this.load(this.id()); });
  }

  private async load(id: string): Promise<void> {
    try {
      const c = await firstValueFrom(this.api.get(id));
      this.c.set(c);
      this.priority = c.priority ?? 'Medium';
      this.departmentId = c.departmentId;
      if (this.canAssign()) this.workers.set(await firstValueFrom(this.api.eligibleWorkers(id)));
    } catch (e) {
      this.error.set(toApiError(e).message);
    }
  }

  /** Strips spaces so the dialler gets a plain +91… number. */
  protected telHref(phone: string): string { return phone.replace(/[^+\d]/g, ''); }

  protected async logCall(id: string): Promise<void> {
    await this.act(this.api.logCall(id, this.callOutcome, this.callNotes.trim() || null), 'Call logged.');
    if (!this.error()) { this.callNotes = ''; this.callOutcome = 'Answered'; }
  }

  protected transfer(c: OfficerComplaintDetail): void {
    const name = this.lookups()?.departments.find(d => d.id === this.departmentId)?.name ?? 'the selected department';
    if (!confirm(`Transfer ${c.complaintNumber} to ${name}? It will leave your queue.`)) return;
    void this.act(this.api.department(c.id, this.departmentId, c.rowVersion), `Transferred to ${name}.`);
  }

  protected async act(request: Observable<unknown>, success: string): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    this.conflict.set(false);
    try {
      await firstValueFrom(request, { defaultValue: undefined });
      this.notice.set(success);
      this.reason = '';
      this.note = '';
      this.workerId = '';
    } catch (e) {
      const err = toApiError(e);
      if (err.code === 'concurrency_conflict') this.conflict.set(true);
      else this.error.set(err.message);
    } finally {
      await this.load(this.id());
      this.busy.set(false);
    }
  }
}
