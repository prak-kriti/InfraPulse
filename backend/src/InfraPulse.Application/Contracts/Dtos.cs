using InfraPulse.Domain;

namespace InfraPulse.Application.Contracts;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

// ---------------------------------------------------------------- auth

public sealed record RegisterRequest(string FullName, string Email, string Password, string? PhoneNumber);
public sealed record LoginRequest(string Email, string Password);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record ForgotPasswordRequest(string Email);
public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);

public sealed record UserProfileDto(
    Guid Id, string FullName, string Email, string Role, int? DepartmentId, string? Department, bool MustChangePassword);

public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, UserProfileDto User);
public sealed record PortalTicketDto(string Ticket, DateTimeOffset ExpiresAt);

/// <summary>Internal auth result; the refresh token is delivered as an HttpOnly cookie, never in the JSON body.</summary>
public sealed record AuthResult(AuthResponse Response, string RefreshToken, DateTimeOffset RefreshExpiresAt);

// ---------------------------------------------------------------- lookups

public sealed record DepartmentDto(int Id, string Code, string Name, bool IsActive);
public sealed record WardDto(int Id, string Code, string Name, double CentroidLatitude, double CentroidLongitude, bool IsActive);
public sealed record CategoryDto(int Id, string Name, int DepartmentId, string Department, Priority DefaultPriority, bool IsActive);
public sealed record LookupsDto(IReadOnlyList<DepartmentDto> Departments, IReadOnlyList<WardDto> Wards, IReadOnlyList<CategoryDto> Categories);

// ---------------------------------------------------------------- complaints (shared)

public sealed record ComplaintSummaryDto(
    Guid Id, string ComplaintNumber, string Title, string Category, string Ward, string Department,
    ComplaintStatus Status, Priority? Priority, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? DueAt, bool IsOverdue, string? AssignedWorker, string? HandlingOfficer = null);

public sealed record HistoryDto(ComplaintStatus? FromStatus, ComplaintStatus ToStatus, string ActorRole, string? Note, DateTimeOffset OccurredAt);
public sealed record PhotoDto(Guid Id, PhotoKind Kind, int Width, int Height, DateTimeOffset UploadedAt, string Url);
public sealed record ReopenRequestDto(Guid Id, Guid ComplaintId, string? ComplaintNumber, string Reason, ReopenRequestStatus Status,
    DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt, string? DecisionNote);
public sealed record WorkLogDto(Guid Id, string Note, DateTimeOffset CreatedAt);

// ---------------------------------------------------------------- citizen

public sealed record CreateComplaintRequest(
    string Title, string Description, int CategoryId, int WardId, double Latitude, double Longitude, string? AddressText);

public sealed record CitizenComplaintDetailDto(
    Guid Id, string ComplaintNumber, string Title, string Description, string Category, string Ward, string Department,
    double Latitude, double Longitude, string? AddressText, ComplaintStatus Status, Priority? Priority,
    DateTimeOffset CreatedAt, DateTimeOffset? DueAt, DateTimeOffset? ResolvedAt, string? RejectionReason,
    int ReopenCount, bool CanRequestReopen, bool CanUploadPhotos, bool HasWorkerAssigned,
    IReadOnlyList<HistoryDto> History, IReadOnlyList<PhotoDto> Photos, IReadOnlyList<ReopenRequestDto> ReopenRequests,
    IReadOnlyList<CitizenCallDto> OfficerCalls);

/// <summary>What a citizen sees about calls from the municipality: when and the outcome, never internal notes or staff names.</summary>
public sealed record CitizenCallDto(DateTimeOffset CalledAt, CallOutcome Outcome);

public sealed record ReopenRequestBody(string Reason);

// ---------------------------------------------------------------- officer

public sealed record OfficerQueueQuery(
    ComplaintStatus? Status = null, int? WardId = null, int? CategoryId = null, Priority? Priority = null,
    bool? Overdue = null, string? Search = null, int Page = 1, int PageSize = 20, bool? Mine = null);

public sealed record AssignmentDto(
    Guid Id, Guid WorkerId, string WorkerName, AssignmentStatus Status, DateTimeOffset AssignedAt,
    DateTimeOffset? RespondedAt, string? DeclineReason, DateTimeOffset? StartedAt, DateTimeOffset? SubmittedAt,
    string? SubmissionNote, DateTimeOffset? ReviewedAt, string? ReviewNote, int ReturnCount, string? OfficerNote,
    IReadOnlyList<WorkLogDto> WorkLogs);

public sealed record OfficerComplaintDetailDto(
    Guid Id, string ComplaintNumber, string Title, string Description, int CategoryId, string Category,
    int WardId, string Ward, int DepartmentId, string Department, double Latitude, double Longitude, string? AddressText,
    ComplaintStatus Status, Priority? Priority, string CitizenName, DateTimeOffset CreatedAt, DateTimeOffset? VerifiedAt,
    DateTimeOffset? DueAt, bool IsOverdue, DateTimeOffset? ResolvedAt, string? RejectionReason, int ReopenCount,
    IReadOnlyList<AssignmentDto> Assignments, IReadOnlyList<PhotoDto> Photos, IReadOnlyList<HistoryDto> History,
    IReadOnlyList<ReopenRequestDto> ReopenRequests, string RowVersion,
    string? CitizenPhone, Guid? HandlingOfficerId, string? HandlingOfficerName, bool CanLogCalls, IReadOnlyList<CallLogDto> Calls);

public sealed record CallLogDto(Guid Id, CallOutcome Outcome, string? Notes, string OfficerName, DateTimeOffset CalledAt);
public sealed record LogCallRequest(CallOutcome Outcome, string? Notes);

public sealed record VerifyRequest(Priority Priority, string? RowVersion);
public sealed record RejectRequest(string Reason, string? RowVersion);
public sealed record ChangePriorityRequest(Priority Priority, string? RowVersion);
public sealed record ChangeDepartmentRequest(int DepartmentId, string? RowVersion);
public sealed record AssignRequest(Guid WorkerId, string? Note, string? RowVersion);
public sealed record ReviewRequest(bool Approve, string? Note, string? RowVersion);
public sealed record OfficerReopenRequest(string Reason, string? RowVersion);
public sealed record DecideReopenRequest(bool Approve, string? Note);

public sealed record EligibleWorkerDto(Guid Id, string FullName, int ActiveAssignments);

public sealed record OfficerDashboardDto(
    string Department, int Submitted, int Verified, int Assigned, int InProgress, int PendingReview,
    int Reopened, int Overdue, int ResolvedLast30Days, int PendingReopenRequests, int MyOpenTickets = 0);

// ---------------------------------------------------------------- field worker

public sealed record WorkerAssignmentSummaryDto(
    Guid AssignmentId, Guid ComplaintId, string ComplaintNumber, string Title, string Category, string Ward,
    Priority? Priority, AssignmentStatus Status, ComplaintStatus ComplaintStatus, DateTimeOffset AssignedAt,
    DateTimeOffset? DueAt, bool IsOverdue);

public sealed record WorkerAssignmentDetailDto(
    Guid AssignmentId, Guid ComplaintId, string ComplaintNumber, string Title, string Description, string Category,
    string Ward, double Latitude, double Longitude, string? AddressText, Priority? Priority,
    AssignmentStatus Status, ComplaintStatus ComplaintStatus, DateTimeOffset AssignedAt, DateTimeOffset? DueAt,
    bool IsOverdue, string? OfficerNote, string? ReviewNote, int ReturnCount,
    IReadOnlyList<PhotoDto> Photos, IReadOnlyList<WorkLogDto> WorkLogs);

public sealed record DeclineRequest(string Reason);
public sealed record WorkLogRequest(string Note);
public sealed record SubmitWorkRequest(string? Note);

// ---------------------------------------------------------------- map & analytics

public sealed record MapMarkerDto(
    Guid? Id, string? ComplaintNumber, string? Title, double Latitude, double Longitude, ComplaintStatus Status,
    string Category, Priority? Priority, bool IsOverdue, bool IsPrecise);

public sealed record CountItem(string Label, int Count);
public sealed record WorkloadItem(string Worker, int Active, int CompletedLast30Days);
public sealed record TrendPoint(string Period, int Submitted, int Resolved);

public sealed record AnalyticsDto(
    string Scope, int Total, int Open, int Overdue, double? AverageResolutionHours,
    IReadOnlyList<CountItem> ByStatus, IReadOnlyList<CountItem> ByWard, IReadOnlyList<CountItem> ByCategory,
    IReadOnlyList<CountItem> ByPriority, IReadOnlyList<TrendPoint> Monthly, IReadOnlyList<WorkloadItem>? Workload);

// ---------------------------------------------------------------- admin

public sealed record UserDto(
    Guid Id, string FullName, string Email, string Role, int? DepartmentId, string? Department,
    bool IsActive, bool MustChangePassword, bool IsLockedOut, DateTimeOffset CreatedAt);

/// <summary>
/// Account monitoring for administrators: account status, sign-in security, sessions, de-identified workload counts
/// and recent account activity (event types and times only, no complaint content: BR-37).
/// </summary>
public sealed record UserDetailDto(
    UserDto User, string? PhoneNumber, DateTimeOffset? LastSignInAt, int FailedSignIns, DateTimeOffset? LockoutEnd,
    int ActiveSessions, IReadOnlyList<CountItem> Workload, IReadOnlyList<AccountEventDto> RecentActivity);
public sealed record AccountEventDto(string EventType, string? EntityType, string? ActorRole, bool ByThisUser, DateTimeOffset OccurredAt);

/// <summary>The signed-in user's own profile (every role).</summary>
public sealed record ProfileDto(
    Guid Id, string FullName, string Email, string Role, string? Department, string? PhoneNumber,
    DateTimeOffset CreatedAt, DateTimeOffset? LastSignInAt);
public sealed record UpdateProfileRequest(string FullName, string? PhoneNumber);

public sealed record UserQuery(string? Search = null, string? Role = null, int Page = 1, int PageSize = 20);
public sealed record CreateStaffRequest(string FullName, string Email, string Role, int? DepartmentId, string TemporaryPassword);
public sealed record UpdateUserRequest(string FullName, int? DepartmentId, bool IsActive);
public sealed record ChangeRoleRequest(string Role, int? DepartmentId);
public sealed record AdminResetPasswordRequest(string TemporaryPassword);

public sealed record UpsertDepartmentRequest(string Code, string Name, bool IsActive);
public sealed record UpsertWardRequest(string Code, string Name, double CentroidLatitude, double CentroidLongitude, bool IsActive);
public sealed record UpsertCategoryRequest(string Name, int DepartmentId, Priority DefaultPriority, bool IsActive);
public sealed record ResolutionPolicyDto(Priority Priority, int ResolutionHours);

public sealed record AuditQuery(string? EventType = null, string? EntityType = null, Guid? ActorId = null,
    DateTimeOffset? From = null, DateTimeOffset? To = null, int Page = 1, int PageSize = 50);

public sealed record AuditEventDto(long Id, string EventType, Guid? ActorId, string? ActorRole, string? EntityType,
    string? EntityId, string? Details, DateTimeOffset OccurredAt);

// Ticket administration: de-identified references only (BR-37). No title, description, citizen identity,
// photos, precise location or call notes are ever returned to administrators.
public sealed record AdminTicketQuery(
    ComplaintStatus? Status = null, int? DepartmentId = null, int? WardId = null, bool? Unassigned = null,
    bool? Overdue = null, string? Number = null, int Page = 1, int PageSize = 25);

public sealed record AdminTicketDto(
    Guid Id, string TicketNumber, string Category, string Ward, int DepartmentId, string Department,
    ComplaintStatus Status, Priority? Priority, DateTimeOffset CreatedAt, DateTimeOffset? DueAt, bool IsOverdue,
    Guid? HandlingOfficerId, string? HandlingOfficer, int CallCount, DateTimeOffset? LastCallAt);

public sealed record DepartmentTicketStats(int DepartmentId, string Department, int Open, int Unassigned, int Overdue);
public sealed record OfficerTicketLoad(Guid OfficerId, string Officer, string Department, int OpenTickets, int CallsLast7Days);

public sealed record AdminTicketDashboardDto(
    int Total, int Open, int Unassigned, int Overdue, int ResolvedLast30Days,
    IReadOnlyList<CountItem> ByStatus, IReadOnlyList<DepartmentTicketStats> ByDepartment, IReadOnlyList<OfficerTicketLoad> OfficerLoad);

public sealed record AssignHandlingOfficerRequest(Guid OfficerId);

public sealed record FixtureImportResult(int Departments, int Wards, int Categories, int Users, int Complaints, IReadOnlyList<string> Warnings);
