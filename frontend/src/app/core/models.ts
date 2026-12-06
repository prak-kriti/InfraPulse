// TypeScript mirrors of the API contracts (InfraPulse.Application.Contracts). Enums are serialised as strings.

export type Role = 'Citizen' | 'Officer' | 'FieldWorker' | 'Administrator';
export type ComplaintStatus =
  | 'Submitted' | 'Verified' | 'Rejected' | 'Assigned' | 'InProgress' | 'PendingReview' | 'Resolved' | 'Reopened';
export type Priority = 'Low' | 'Medium' | 'High' | 'Critical';
export type AssignmentStatus = 'Pending' | 'Accepted' | 'Declined' | 'InProgress' | 'Submitted' | 'Completed' | 'Cancelled';
export type PhotoKind = 'Report' | 'Before' | 'After';
export type ReopenRequestStatus = 'Pending' | 'Approved' | 'Rejected';
export type CallOutcome = 'Answered' | 'NoAnswer' | 'Busy' | 'WrongNumber' | 'CallbackRequested';

export const COMPLAINT_STATUSES: ComplaintStatus[] =
  ['Submitted', 'Verified', 'Rejected', 'Assigned', 'InProgress', 'PendingReview', 'Resolved', 'Reopened'];
export const PRIORITIES: Priority[] = ['Low', 'Medium', 'High', 'Critical'];
export const ROLES: Role[] = ['Citizen', 'Officer', 'FieldWorker', 'Administrator'];
export const CALL_OUTCOMES: CallOutcome[] = ['Answered', 'NoAnswer', 'Busy', 'WrongNumber', 'CallbackRequested'];

export interface PagedResult<T> { items: T[]; page: number; pageSize: number; totalCount: number; }

export interface UserProfile {
  id: string; fullName: string; email: string; role: Role;
  departmentId: number | null; department: string | null; mustChangePassword: boolean;
}
export interface AuthResponse { accessToken: string; expiresAt: string; user: UserProfile; }

export interface Department { id: number; code: string; name: string; isActive: boolean; }
export interface Ward { id: number; code: string; name: string; centroidLatitude: number; centroidLongitude: number; isActive: boolean; }
export interface Category { id: number; name: string; departmentId: number; department: string; defaultPriority: Priority; isActive: boolean; }
export interface Lookups { departments: Department[]; wards: Ward[]; categories: Category[]; }

export interface ComplaintSummary {
  id: string; complaintNumber: string; title: string; category: string; ward: string; department: string;
  status: ComplaintStatus; priority: Priority | null; createdAt: string; updatedAt: string; dueAt: string | null;
  isOverdue: boolean; assignedWorker: string | null; handlingOfficer?: string | null;
}
export interface History { fromStatus: ComplaintStatus | null; toStatus: ComplaintStatus; actorRole: string; note: string | null; occurredAt: string; }
export interface Photo { id: string; kind: PhotoKind; width: number; height: number; uploadedAt: string; url: string; }
export interface ReopenRequest {
  id: string; complaintId: string; complaintNumber: string | null; reason: string; status: ReopenRequestStatus;
  createdAt: string; decidedAt: string | null; decisionNote: string | null;
}
export interface WorkLog { id: string; note: string; createdAt: string; }

export interface CreateComplaint {
  title: string; description: string; categoryId: number; wardId: number; latitude: number; longitude: number; addressText: string | null;
}
export interface CitizenComplaintDetail {
  id: string; complaintNumber: string; title: string; description: string; category: string; ward: string; department: string;
  latitude: number; longitude: number; addressText: string | null; status: ComplaintStatus; priority: Priority | null;
  createdAt: string; dueAt: string | null; resolvedAt: string | null; rejectionReason: string | null; reopenCount: number;
  canRequestReopen: boolean; canUploadPhotos: boolean; hasWorkerAssigned: boolean;
  history: History[]; photos: Photo[]; reopenRequests: ReopenRequest[];
  officerCalls: { calledAt: string; outcome: CallOutcome }[];
}

export interface Assignment {
  id: string; workerId: string; workerName: string; status: AssignmentStatus; assignedAt: string; respondedAt: string | null;
  declineReason: string | null; startedAt: string | null; submittedAt: string | null; submissionNote: string | null;
  reviewedAt: string | null; reviewNote: string | null; returnCount: number; officerNote: string | null; workLogs: WorkLog[];
}
export interface OfficerComplaintDetail {
  id: string; complaintNumber: string; title: string; description: string; categoryId: number; category: string;
  wardId: number; ward: string; departmentId: number; department: string; latitude: number; longitude: number;
  addressText: string | null; status: ComplaintStatus; priority: Priority | null; citizenName: string; createdAt: string;
  verifiedAt: string | null; dueAt: string | null; isOverdue: boolean; resolvedAt: string | null; rejectionReason: string | null;
  reopenCount: number; assignments: Assignment[]; photos: Photo[]; history: History[]; reopenRequests: ReopenRequest[];
  rowVersion: string; citizenPhone: string | null; handlingOfficerId: string | null; handlingOfficerName: string | null;
  canLogCalls: boolean; calls: CallLog[];
}
export interface CallLog { id: string; outcome: CallOutcome; notes: string | null; officerName: string; calledAt: string; }
export interface OfficerQueueQuery {
  status?: ComplaintStatus | null; wardId?: number | null; categoryId?: number | null; priority?: Priority | null;
  overdue?: boolean | null; search?: string | null; mine?: boolean | null; page?: number; pageSize?: number;
}
export interface EligibleWorker { id: string; fullName: string; activeAssignments: number; }
export interface OfficerDashboard {
  department: string; submitted: number; verified: number; assigned: number; inProgress: number; pendingReview: number;
  reopened: number; overdue: number; resolvedLast30Days: number; pendingReopenRequests: number; myOpenTickets: number;
}

export interface WorkerAssignmentSummary {
  assignmentId: string; complaintId: string; complaintNumber: string; title: string; category: string; ward: string;
  priority: Priority | null; status: AssignmentStatus; complaintStatus: ComplaintStatus; assignedAt: string;
  dueAt: string | null; isOverdue: boolean;
}
export interface WorkerAssignmentDetail extends WorkerAssignmentSummary {
  description: string; latitude: number; longitude: number; addressText: string | null; officerNote: string | null;
  reviewNote: string | null; returnCount: number; photos: Photo[]; workLogs: WorkLog[];
}

export interface MapMarker {
  id: string | null; complaintNumber: string | null; title: string | null; latitude: number; longitude: number;
  status: ComplaintStatus; category: string; priority: Priority | null; isOverdue: boolean; isPrecise: boolean;
}
export interface CountItem { label: string; count: number; }
export interface Analytics {
  scope: string; total: number; open: number; overdue: number; averageResolutionHours: number | null;
  byStatus: CountItem[]; byWard: CountItem[]; byCategory: CountItem[]; byPriority: CountItem[];
  monthly: { period: string; submitted: number; resolved: number }[];
  workload: { worker: string; active: number; completedLast30Days: number }[] | null;
}

export interface AdminUser {
  id: string; fullName: string; email: string; role: Role; departmentId: number | null; department: string | null;
  isActive: boolean; mustChangePassword: boolean; isLockedOut: boolean; createdAt: string;
}
export interface UserDetail {
  user: AdminUser; phoneNumber: string | null; lastSignInAt: string | null; failedSignIns: number; lockoutEnd: string | null;
  activeSessions: number; workload: CountItem[];
  recentActivity: { eventType: string; entityType: string | null; actorRole: string | null; byThisUser: boolean; occurredAt: string }[];
}
export interface Profile {
  id: string; fullName: string; email: string; role: Role; department: string | null; phoneNumber: string | null;
  createdAt: string; lastSignInAt: string | null;
}
export interface ResolutionPolicy { priority: Priority; resolutionHours: number; }
export interface AuditEvent {
  id: number; eventType: string; actorId: string | null; actorRole: string | null; entityType: string | null;
  entityId: string | null; details: string | null; occurredAt: string;
}

/** De-identified ticket reference for administrators (BR-37): no title, description, citizen, photos or location. */
export interface AdminTicket {
  id: string; ticketNumber: string; category: string; ward: string; departmentId: number; department: string;
  status: ComplaintStatus; priority: Priority | null; createdAt: string; dueAt: string | null; isOverdue: boolean;
  handlingOfficerId: string | null; handlingOfficer: string | null; callCount: number; lastCallAt: string | null;
}
export interface AdminTicketQuery {
  status?: ComplaintStatus | null; departmentId?: number | null; wardId?: number | null; unassigned?: boolean | null;
  overdue?: boolean | null; number?: string | null; page?: number; pageSize?: number;
}
export interface AdminTicketDashboard {
  total: number; open: number; unassigned: number; overdue: number; resolvedLast30Days: number; byStatus: CountItem[];
  byDepartment: { departmentId: number; department: string; open: number; unassigned: number; overdue: number }[];
  officerLoad: { officerId: string; officer: string; department: string; openTickets: number; callsLast7Days: number }[];
}
