import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { AuthService } from './core/auth.service';
import { authGuard, guestGuard, roleGuard } from './core/guards';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    redirectTo: () => {
      const auth = inject(AuthService);
      return auth.isAuthenticated() ? auth.homeFor() : '/login';
    },
  },

  // ---- public
  { path: 'login', canActivate: [guestGuard], title: 'Sign in', loadComponent: () => import('./features/auth/login').then(m => m.LoginPage) },
  { path: 'register', canActivate: [guestGuard], title: 'Create account', loadComponent: () => import('./features/auth/register').then(m => m.RegisterPage) },
  { path: 'forgot-password', title: 'Forgot password', loadComponent: () => import('./features/auth/password-reset').then(m => m.ForgotPasswordPage) },
  { path: 'reset-password', title: 'Reset password', loadComponent: () => import('./features/auth/password-reset').then(m => m.ResetPasswordPage) },

  // ---- authenticated
  { path: 'change-password', canActivate: [authGuard], title: 'Change password', loadComponent: () => import('./features/auth/change-password').then(m => m.ChangePasswordPage) },

  {
    path: 'citizen',
    canActivate: [authGuard, roleGuard('Citizen')],
    children: [
      { path: '', title: 'My complaints', loadComponent: () => import('./features/citizen/my-complaints').then(m => m.MyComplaintsPage) },
      { path: 'new', title: 'Report an issue', loadComponent: () => import('./features/citizen/new-complaint').then(m => m.NewComplaintPage) },
      { path: 'complaints/:id', title: 'Complaint', loadComponent: () => import('./features/citizen/complaint-detail').then(m => m.CitizenComplaintPage) },
    ],
  },
  {
    path: 'officer',
    canActivate: [authGuard, roleGuard('Officer')],
    children: [
      { path: '', title: 'Officer dashboard', loadComponent: () => import('./features/officer/officer-dashboard').then(m => m.OfficerDashboardPage) },
      { path: 'complaints/:id', title: 'Complaint', loadComponent: () => import('./features/officer/officer-complaint').then(m => m.OfficerComplaintPage) },
      { path: 'reopen-requests', title: 'Reopen requests', loadComponent: () => import('./features/officer/reopen-requests').then(m => m.ReopenRequestsPage) },
    ],
  },
  {
    path: 'worker',
    canActivate: [authGuard, roleGuard('FieldWorker')],
    children: [
      { path: '', title: 'My assignments', loadComponent: () => import('./features/worker/worker-assignments').then(m => m.WorkerAssignmentsPage) },
      { path: 'assignments/:id', title: 'Assignment', loadComponent: () => import('./features/worker/worker-assignment').then(m => m.WorkerAssignmentPage) },
    ],
  },
  {
    path: 'map',
    canActivate: [authGuard, roleGuard('Citizen', 'Officer', 'FieldWorker')],
    title: 'Map',
    loadComponent: () => import('./features/map/map-page').then(m => m.MapPage),
  },
  {
    path: 'analytics',
    canActivate: [authGuard, roleGuard('Officer', 'Administrator')],
    title: 'Analytics',
    loadComponent: () => import('./features/analytics/analytics-page').then(m => m.AnalyticsPage),
  },
  { path: 'profile', canActivate: [authGuard], title: 'My profile', loadComponent: () => import('./features/profile/profile-page').then(m => m.ProfilePage) },
  {
    path: 'open-portal',
    canActivate: [authGuard, roleGuard('Officer', 'FieldWorker', 'Administrator')],
    title: 'Operations Portal',
    loadComponent: () => import('./features/portal/open-portal').then(m => m.OpenPortalPage),
  },
  {
    path: 'admin',
    canActivate: [authGuard, roleGuard('Administrator')],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'tickets' },
      { path: 'tickets', title: 'Ticket dashboard', loadComponent: () => import('./features/admin/admin-tickets').then(m => m.AdminTicketsPage) },
      { path: 'users', title: 'Users', loadComponent: () => import('./features/admin/admin-users').then(m => m.AdminUsersPage) },
      { path: 'users/:id', title: 'Account', loadComponent: () => import('./features/admin/admin-user-detail').then(m => m.AdminUserDetailPage) },
      { path: 'master-data', title: 'Master data', loadComponent: () => import('./features/admin/admin-master-data').then(m => m.AdminMasterDataPage) },
      { path: 'policies', title: 'Resolution policies', loadComponent: () => import('./features/admin/admin-policies').then(m => m.AdminPoliciesPage) },
      { path: 'audit', title: 'Audit trail', loadComponent: () => import('./features/admin/admin-audit').then(m => m.AdminAuditPage) },
    ],
  },
  { path: '**', redirectTo: '' },
];
