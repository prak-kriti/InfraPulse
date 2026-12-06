import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, shareReplay } from 'rxjs';
import {
  AdminTicket, AdminTicketDashboard, AdminTicketQuery, AdminUser, CallLog, CallOutcome, Profile, UserDetail, Analytics, AuditEvent, Category, CitizenComplaintDetail, ComplaintStatus, ComplaintSummary, CreateComplaint,
  Department, EligibleWorker, Lookups, MapMarker, OfficerComplaintDetail, OfficerDashboard, OfficerQueueQuery, PagedResult,
  Photo, PhotoKind, Priority, ReopenRequest, ResolutionPolicy, Role, Ward, WorkLog, WorkerAssignmentDetail,
  WorkerAssignmentSummary,
} from './models';
import { AuthService } from './auth.service';

function params(obj: object): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(obj)) {
    if (v !== null && v !== undefined && v !== '') p = p.set(k, String(v));
  }
  return p;
}

function fileForm(file: File): FormData {
  const form = new FormData();
  form.append('file', file, file.name);
  return form;
}

@Injectable({ providedIn: 'root' })
export class LookupApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private cache$: Observable<Lookups> | null = null;
  private cacheOwner: string | null = null;

  /** Cached per signed-in user (administrators also receive inactive entries). */
  lookups(force = false): Observable<Lookups> {
    const owner = this.auth.user()?.id ?? null;
    if (force || !this.cache$ || owner !== this.cacheOwner) {
      this.cacheOwner = owner;
      this.cache$ = this.http.get<Lookups>('/api/lookups').pipe(shareReplay(1));
    }
    return this.cache$;
  }
}

@Injectable({ providedIn: 'root' })
export class ProfileApi {
  private readonly http = inject(HttpClient);
  get() { return this.http.get<Profile>('/api/profile'); }
  update(body: { fullName: string; phoneNumber: string | null }) { return this.http.put<Profile>('/api/profile', body); }
}

@Injectable({ providedIn: 'root' })
export class CitizenApi {
  private readonly http = inject(HttpClient);
  list(status: ComplaintStatus | null, page = 1, pageSize = 20) {
    return this.http.get<PagedResult<ComplaintSummary>>('/api/complaints', { params: params({ status, page, pageSize }) });
  }
  get(id: string) { return this.http.get<CitizenComplaintDetail>(`/api/complaints/${id}`); }
  create(body: CreateComplaint) { return this.http.post<CitizenComplaintDetail>('/api/complaints', body); }
  uploadPhoto(id: string, file: File) { return this.http.post<Photo>(`/api/complaints/${id}/photos`, fileForm(file)); }
  requestReopen(id: string, reason: string) { return this.http.post<ReopenRequest>(`/api/complaints/${id}/reopen-requests`, { reason }); }
}

@Injectable({ providedIn: 'root' })
export class OfficerApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/officer';
  dashboard() { return this.http.get<OfficerDashboard>(`${this.base}/dashboard`); }
  queue(q: OfficerQueueQuery) { return this.http.get<PagedResult<ComplaintSummary>>(`${this.base}/complaints`, { params: params(q) }); }
  get(id: string) { return this.http.get<OfficerComplaintDetail>(`${this.base}/complaints/${id}`); }
  eligibleWorkers(id: string) { return this.http.get<EligibleWorker[]>(`${this.base}/complaints/${id}/eligible-workers`); }
  verify(id: string, priority: Priority, rowVersion: string) { return this.http.post<void>(`${this.base}/complaints/${id}/verify`, { priority, rowVersion }); }
  reject(id: string, reason: string, rowVersion: string) { return this.http.post<void>(`${this.base}/complaints/${id}/reject`, { reason, rowVersion }); }
  priority(id: string, priority: Priority, rowVersion: string) { return this.http.put<void>(`${this.base}/complaints/${id}/priority`, { priority, rowVersion }); }
  department(id: string, departmentId: number, rowVersion: string) { return this.http.put<void>(`${this.base}/complaints/${id}/department`, { departmentId, rowVersion }); }
  assign(id: string, workerId: string, note: string | null, rowVersion: string) { return this.http.post<void>(`${this.base}/complaints/${id}/assign`, { workerId, note, rowVersion }); }
  review(id: string, approve: boolean, note: string | null, rowVersion: string) { return this.http.post<void>(`${this.base}/complaints/${id}/review`, { approve, note, rowVersion }); }
  reopen(id: string, reason: string, rowVersion: string) { return this.http.post<void>(`${this.base}/complaints/${id}/reopen`, { reason, rowVersion }); }
  reopenRequests(status: 'Pending' | null = 'Pending') { return this.http.get<ReopenRequest[]>(`${this.base}/reopen-requests`, { params: params({ status }) }); }
  decide(requestId: string, approve: boolean, note: string | null) { return this.http.post<void>(`${this.base}/reopen-requests/${requestId}/decide`, { approve, note }); }
  logCall(id: string, outcome: CallOutcome, notes: string | null) { return this.http.post<CallLog>(`${this.base}/complaints/${id}/calls`, { outcome, notes }); }
}

@Injectable({ providedIn: 'root' })
export class WorkerApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/worker/assignments';
  list(activeOnly: boolean) { return this.http.get<WorkerAssignmentSummary[]>(this.base, { params: params({ activeOnly }) }); }
  get(id: string) { return this.http.get<WorkerAssignmentDetail>(`${this.base}/${id}`); }
  accept(id: string) { return this.http.post<void>(`${this.base}/${id}/accept`, {}); }
  decline(id: string, reason: string) { return this.http.post<void>(`${this.base}/${id}/decline`, { reason }); }
  start(id: string) { return this.http.post<void>(`${this.base}/${id}/start`, {}); }
  addLog(id: string, note: string) { return this.http.post<WorkLog>(`${this.base}/${id}/logs`, { note }); }
  uploadPhoto(id: string, kind: Extract<PhotoKind, 'Before' | 'After'>, file: File) {
    return this.http.post<Photo>(`${this.base}/${id}/photos`, fileForm(file), { params: params({ kind }) });
  }
  submit(id: string, note: string | null) { return this.http.post<void>(`${this.base}/${id}/submit`, { note }); }
}

@Injectable({ providedIn: 'root' })
export class InsightsApi {
  private readonly http = inject(HttpClient);
  map(filter: { status?: ComplaintStatus | null; categoryId?: number | null; wardId?: number | null } = {}) {
    return this.http.get<MapMarker[]>('/api/map/complaints', { params: params(filter) });
  }
  analytics() { return this.http.get<Analytics>('/api/analytics/summary'); }
}

@Injectable({ providedIn: 'root' })
export class AdminApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/admin';
  users(q: { search?: string | null; role?: Role | null; page?: number; pageSize?: number }) {
    return this.http.get<PagedResult<AdminUser>>(`${this.base}/users`, { params: params(q) });
  }
  createUser(body: { fullName: string; email: string; role: Role; departmentId: number | null; temporaryPassword: string }) {
    return this.http.post<AdminUser>(`${this.base}/users`, body);
  }
  updateUser(id: string, body: { fullName: string; departmentId: number | null; isActive: boolean }) {
    return this.http.put<AdminUser>(`${this.base}/users/${id}`, body);
  }
  changeRole(id: string, role: Role, departmentId: number | null) { return this.http.put<AdminUser>(`${this.base}/users/${id}/role`, { role, departmentId }); }
  userDetail(id: string) { return this.http.get<UserDetail>(`${this.base}/users/${id}`); }
  signOutEverywhere(id: string) { return this.http.post<void>(`${this.base}/users/${id}/sign-out-everywhere`, {}); }
  unlock(id: string) { return this.http.post<void>(`${this.base}/users/${id}/unlock`, {}); }
  resetPassword(id: string, temporaryPassword: string) { return this.http.post<void>(`${this.base}/users/${id}/reset-password`, { temporaryPassword }); }

  saveDepartment(id: number | null, body: Omit<Department, 'id'>) {
    return id ? this.http.put<Department>(`${this.base}/departments/${id}`, body) : this.http.post<Department>(`${this.base}/departments`, body);
  }
  saveWard(id: number | null, body: Omit<Ward, 'id'>) {
    return id ? this.http.put<Ward>(`${this.base}/wards/${id}`, body) : this.http.post<Ward>(`${this.base}/wards`, body);
  }
  saveCategory(id: number | null, body: { name: string; departmentId: number; defaultPriority: Priority; isActive: boolean }) {
    return id ? this.http.put<Category>(`${this.base}/categories/${id}`, body) : this.http.post<Category>(`${this.base}/categories`, body);
  }
  ticketDashboard() { return this.http.get<AdminTicketDashboard>(`${this.base}/tickets/dashboard`); }
  tickets(q: AdminTicketQuery) { return this.http.get<PagedResult<AdminTicket>>(`${this.base}/tickets`, { params: params(q) }); }
  assignHandlingOfficer(id: string, officerId: string) { return this.http.put<void>(`${this.base}/tickets/${id}/handling-officer`, { officerId }); }

  policies() { return this.http.get<ResolutionPolicy[]>(`${this.base}/resolution-policies`); }
  savePolicies(p: ResolutionPolicy[]) { return this.http.put<ResolutionPolicy[]>(`${this.base}/resolution-policies`, p); }
  audit(q: { eventType?: string | null; entityType?: string | null; page?: number; pageSize?: number }) {
    return this.http.get<PagedResult<AuditEvent>>(`${this.base}/audit`, { params: params(q) });
  }
}
