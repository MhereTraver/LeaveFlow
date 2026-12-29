import { api, getToken, setToken, toast, esc, fmtDate, fmtDateTime, fmtDays, statusBadge, roleBadge, avatarHtml, icon } from './api.js';
import { renderBarChart } from './charts.js';
import { openRequestLeaveModal, openRequestDetailDrawer, renderApprovalsView, renderCalendarView, renderReportsView } from './views-leave.js';
import { renderAdminView } from './views-admin.js';

const state = {
  user: null,
  companyName: 'LeaveFlow',
  allowSelfRegistration: true,
  route: 'dashboard',
  unreadNotifications: 0,
  pendingApprovals: 0,
  notifOpen: false,
  adminTab: 'employees',
  approvalsTab: 'Pending',
  myLeaveTab: 'requests',
  calMode: 'grid'
};

// Shared context passed to views
const ctx = {
  get user() { return state.user; },
  get companyName() { return state.companyName; },
  set companyName(v) { state.companyName = v; },
  get adminTab() { return state.adminTab; },
  set adminTab(v) { state.adminTab = v; },
  get approvalsTab() { return state.approvalsTab; },
  set approvalsTab(v) { state.approvalsTab = v; },
  get calYear() { return state.calYear; },
  set calYear(v) { state.calYear = v; },
  get calMonth() { return state.calMonth; },
  set calMonth(v) { state.calMonth = v; },
  get calMode() { return state.calMode; },
  set calMode(v) { state.calMode = v; },
  get calDept() { return state.calDept; },
  set calDept(v) { state.calDept = v; },
  get calMyOnly() { return state.calMyOnly; },
  set calMyOnly(v) { state.calMyOnly = v; },
  get reportYear() { return state.reportYear; },
  set reportYear(v) { state.reportYear = v; },
  get holidayYear() { return state.holidayYear; },
  set holidayYear(v) { state.holidayYear = v; },
  openModal, closeModal, openDrawer, closeDrawer,
  refreshBadges,
  navigate,
  reloadRoute: () => renderRoute(),
  updateChrome
};

// Theme setup
function applyTheme(theme) {
  document.documentElement.setAttribute('data-theme', theme === 'dark' ? 'dark' : 'light');
  localStorage.setItem('lf_theme', theme === 'dark' ? 'dark' : 'light');
}
applyTheme(localStorage.getItem('lf_theme') || 'light');

// Modal & Drawer helpers
function openModal({ title, body, footer, large = false }) {
  const root = document.getElementById('modal-root');
  const box = document.getElementById('modal-container');
  box.className = `modal-card ${large ? 'modal-lg' : ''}`;
  box.innerHTML = `
    <div class="modal-header"><h3>${esc(title)}</h3><button class="icon-btn" data-close>${icon('x')}</button></div>
    <div class="modal-body">${body}</div>
    ${footer ? `<div class="modal-footer">${footer}</div>` : ''}
  `;
  root.classList.remove('hidden');
  box.querySelectorAll('[data-close]').forEach(b => b.onclick = closeModal);
  root.onclick = (e) => { if (e.target === root) closeModal(); };
}
function closeModal() { document.getElementById('modal-root').classList.add('hidden'); }

function openDrawer(html) {
  const root = document.getElementById('drawer-root');
  const box = document.getElementById('drawer-container');
  box.innerHTML = html;
  root.classList.remove('hidden');
  box.querySelectorAll('[data-close-drawer]').forEach(b => b.onclick = closeDrawer);
  root.onclick = (e) => { if (e.target === root) closeDrawer(); };
}
function closeDrawer() { document.getElementById('drawer-root').classList.add('hidden'); }

document.addEventListener('keydown', (e) => {
  if (e.key === 'Escape') { closeModal(); closeDrawer(); state.notifOpen = false; const pop = document.getElementById('notif-pop'); if (pop) pop.classList.add('hidden'); }
});
window.addEventListener('lf-unauthorized', () => { state.user = null; renderAuthScreen(); });

async function boot() {
  try {
    const cfg = await api('/api/auth/config');
    state.companyName = cfg.companyName || 'LeaveFlow';
    state.allowSelfRegistration = cfg.allowSelfRegistration;
  } catch { }

  if (getToken()) {
    try {
      const me = await api('/api/auth/me');
      state.user = me.user;
      state.unreadNotifications = me.unreadNotifications;
      state.pendingApprovals = me.pendingApprovals;
      if (me.user.preferredTheme) applyTheme(me.user.preferredTheme);
      renderShell();
      navigate(location.hash.replace('#/', '') || 'dashboard');
      return;
    } catch { setToken(null); }
  }
  renderAuthScreen();
}

function renderAuthScreen(mode = 'login') {
  const app = document.getElementById('app');
  const isReg = mode === 'register';
  app.innerHTML = `
    <div class="auth-page">
      <div class="auth-hero">
        <div class="auth-brand">
          <span class="brand-mark">${icon('logo')}</span>
          <span>LeaveFlow</span>
        </div>
        <div>
          <h1>Replace legacy leave spreadsheets for good.</h1>
          <p class="lead">A complete, modern, zero-budget annual leave management system with instant manager approvals, team conflict detection, public holiday calendars, and HR compliance reports.</p>
          <div class="auth-features">
            <div class="auth-feat"><strong>Smart Leave Engine</strong><span>Auto-skips weekends & public holidays with half-day support.</span></div>
            <div class="auth-feat"><strong>1-Click Approvals</strong><span>Overlap alerts, handover notes, attachments & bulk approve.</span></div>
            <div class="auth-feat"><strong>Team Timeline</strong><span>Interactive month grid, Gantt planner & .ICS calendar sync.</span></div>
            <div class="auth-feat"><strong>Zero Monthly Cost</strong><span>Single-file SQLite database, CSV migration & instant backup.</span></div>
          </div>
        </div>
        <div class="small" style="color:#94a3b8;">${esc(state.companyName)} · Self-Hosted & Free Tier Ready</div>
      </div>

      <div class="auth-form-panel">
        <div class="auth-card">
          <h2>${isReg ? 'Create Employee Account' : 'Welcome back'}</h2>
          <p class="small muted mt-1">${isReg ? 'Join your company workspace in seconds.' : `Sign in to ${esc(state.companyName)}`}</p>

          <form id="auth-form" class="flex-col gap-3 mt-5">
            ${isReg ? `
              <div class="form-group">
                <label class="form-label">Full Name</label>
                <input class="input" name="fullName" required placeholder="e.g. Jordan Smith" />
              </div>
              <div class="form-group">
                <label class="form-label">Job Title</label>
                <input class="input" name="jobTitle" placeholder="e.g. Software Engineer" />
              </div>
            ` : ''}
            <div class="form-group">
              <label class="form-label">Work Email</label>
              <input class="input" type="email" name="email" id="auth-email" required placeholder="you@company.com" />
            </div>
            <div class="form-group">
              <label class="form-label">Password</label>
              <input class="input" type="password" name="password" id="auth-password" required placeholder="••••••••" />
            </div>
            <button class="btn btn-primary btn-lg w-full mt-2" type="submit">${isReg ? 'Create Account' : 'Sign In'}</button>
          </form>

          ${state.allowSelfRegistration ? `
            <p class="small muted mt-4" style="text-align:center;">
              ${isReg ? `Already have an account? <a href="#" id="toggle-auth">Sign in</a>` : `New employee? <a href="#" id="toggle-auth">Create an account</a>`}
            </p>
          ` : ''}

          ${!isReg ? `
          <div class="demo-pills">
            <div class="xs muted bold" style="text-transform:uppercase;letter-spacing:0.05em;">Quick Demo Access (Password123!)</div>
            <div class="demo-grid">
              <button class="demo-btn" data-demo="employee@leaveflow.local"><strong>Employee</strong><span>Lerato</span></button>
              <button class="demo-btn" data-demo="manager@leaveflow.local"><strong>Manager</strong><span>Thabo</span></button>
              <button class="demo-btn" data-demo="admin@leaveflow.local"><strong>HR Admin</strong><span>Naledi</span></button>
            </div>
          </div>` : ''}
        </div>
      </div>
    </div>
  `;

  const toggle = document.getElementById('toggle-auth');
  if (toggle) toggle.onclick = (e) => { e.preventDefault(); renderAuthScreen(isReg ? 'login' : 'register'); };

  app.querySelectorAll('[data-demo]').forEach(btn => {
    btn.onclick = () => {
      document.getElementById('auth-email').value = btn.dataset.demo;
      document.getElementById('auth-password').value = 'Password123!';
      document.getElementById('auth-form').requestSubmit();
    };
  });

  document.getElementById('auth-form').onsubmit = async (e) => {
    e.preventDefault();
    const f = new FormData(e.target);
    try {
      const endpoint = isReg ? '/api/auth/register' : '/api/auth/login';
      const body = isReg
        ? { fullName: f.get('fullName'), jobTitle: f.get('jobTitle'), email: f.get('email'), password: f.get('password') }
        : { email: f.get('email'), password: f.get('password') };
      const res = await api(endpoint, { method: 'POST', body });
      setToken(res.token);
      state.user = res.user;
      await refreshBadges();
      renderShell();
      navigate('dashboard');
      toast(`Welcome, ${res.user.fullName.split(' ')[0]}!`, 'success');
    } catch (err) { toast(err.message, 'error'); }
  };
}

function getNavItems() {
  const role = state.user?.role;
  const items = [
    { id: 'dashboard', label: 'Dashboard', icon: 'dashboard', section: 'Workspace' },
    { id: 'my-leave', label: 'My Leave', icon: 'fileText', section: 'Workspace' },
    { id: 'calendar', label: 'Team Calendar', icon: 'calendar', section: 'Workspace' }
  ];
  if (role === 'Manager' || role === 'HRAdmin') {
    items.push({ id: 'approvals', label: 'Approvals', icon: 'checkCircle', section: 'Management', badge: state.pendingApprovals });
    items.push({ id: 'reports', label: 'Reports & Analytics', icon: 'barChart', section: 'Management' });
  }
  if (role === 'HRAdmin') {
    items.push({ id: 'admin', label: 'HR Administration', icon: 'settings', section: 'Administration' });
  }
  items.push({ id: 'profile', label: 'Profile & Security', icon: 'shield', section: 'Account' });
  return items;
}

function renderShell() {
  const app = document.getElementById('app');
  app.innerHTML = `
    <div class="sidebar-overlay" id="sidebar-overlay"></div>
    <div class="app-shell">
      <aside class="sidebar" id="sidebar">
        <div class="sidebar-head">
          <span class="brand-mark" style="width:32px;height:32px;">${icon('logo')}</span>
          <div class="sidebar-brand-text">
            <strong>LeaveFlow</strong>
            <span id="chrome-company">${esc(state.companyName)}</span>
          </div>
        </div>
        <nav class="sidebar-nav" id="sidebar-nav"></nav>
        <div class="sidebar-foot">
          <div class="user-chip" id="user-chip">
            ${avatarHtml(state.user.fullName, state.user.avatarColor)}
            <div style="min-width:0;flex:1;">
              <div class="bold small truncate" id="chrome-username">${esc(state.user.fullName)}</div>
              <div class="xs muted truncate">${esc(state.user.role === 'HRAdmin' ? 'HR Admin' : state.user.role)}</div>
            </div>
            <button class="btn btn-ghost btn-sm" id="btn-logout" title="Sign out">${icon('logout')}</button>
          </div>
        </div>
      </aside>

      <div class="main-area">
        <header class="topbar">
          <div class="flex items-center gap-3">
            <button class="mobile-menu-btn" id="btn-mobile-menu">${icon('menu')}</button>
            <div class="topbar-title">
              <h1 id="page-title">Dashboard</h1>
              <span id="page-subtitle">Overview</span>
            </div>
          </div>
          <div class="flex items-center gap-2">
            <button class="btn btn-primary" id="btn-new-leave">${icon('plus')} <span>Request Leave</span></button>
            <button class="icon-btn" id="btn-theme" title="Toggle theme">${icon(document.documentElement.getAttribute('data-theme') === 'dark' ? 'sun' : 'moon')}</button>
            <div class="notif-wrapper">
              <button class="icon-btn" id="btn-notif" title="Notifications">
                ${icon('bell')}
                <span class="notif-dot ${state.unreadNotifications > 0 ? '' : 'hidden'}" id="notif-badge">${state.unreadNotifications}</span>
              </button>
              <div class="notif-popover hidden" id="notif-pop"></div>
            </div>
          </div>
        </header>

        <main class="page-content" id="page-content"></main>
      </div>
    </div>
  `;

  updateChrome();

  document.getElementById('btn-new-leave').onclick = () => openRequestLeaveModal(ctx);
  document.getElementById('btn-logout').onclick = async (e) => {
    e.stopPropagation();
    await api('/api/auth/logout', { method: 'POST' }).catch(() => {});
    setToken(null); state.user = null; renderAuthScreen();
  };
  document.getElementById('user-chip').onclick = () => navigate('profile');
  document.getElementById('btn-theme').onclick = () => {
    const next = document.documentElement.getAttribute('data-theme') === 'dark' ? 'light' : 'dark';
    applyTheme(next);
    document.getElementById('btn-theme').innerHTML = icon(next === 'dark' ? 'sun' : 'moon');
    api('/api/auth/profile', { method: 'PUT', body: { fullName: state.user.fullName, phone: state.user.phone, jobTitle: state.user.jobTitle, preferredTheme: next } }).catch(() => {});
  };
  document.getElementById('btn-mobile-menu').onclick = () => {
    document.getElementById('sidebar').classList.toggle('open');
    document.getElementById('sidebar-overlay').classList.toggle('open');
  };
  document.getElementById('sidebar-overlay').onclick = () => {
    document.getElementById('sidebar').classList.remove('open');
    document.getElementById('sidebar-overlay').classList.remove('open');
  };
  document.getElementById('btn-notif').onclick = async (e) => {
    e.stopPropagation();
    const pop = document.getElementById('notif-pop');
    state.notifOpen = !state.notifOpen;
    pop.classList.toggle('hidden', !state.notifOpen);
    if (state.notifOpen) await loadNotificationsPopover(pop);
  };
  document.addEventListener('click', (e) => {
    if (!e.target.closest('.notif-wrapper')) {
      state.notifOpen = false;
      const pop = document.getElementById('notif-pop');
      if (pop) pop.classList.add('hidden');
    }
  });
}

function updateChrome() {
  const nav = document.getElementById('sidebar-nav');
  if (!nav) return;
  const companyEl = document.getElementById('chrome-company');
  if (companyEl) companyEl.textContent = state.companyName;
  const badgeEl = document.getElementById('notif-badge');
  if (badgeEl) {
    badgeEl.textContent = state.unreadNotifications;
    badgeEl.classList.toggle('hidden', state.unreadNotifications <= 0);
  }
  const userEl = document.getElementById('chrome-username');
  if (userEl && state.user) userEl.textContent = state.user.fullName;

  const items = getNavItems();
  let lastSec = '';
  nav.innerHTML = items.map(it => {
    let head = '';
    if (it.section !== lastSec) { head = `<div class="nav-section">${esc(it.section)}</div>`; lastSec = it.section; }
    return `${head}<button class="nav-item ${state.route === it.id ? 'active' : ''}" data-route="${it.id}">${icon(it.icon)}<span>${esc(it.label)}</span>${it.badge > 0 ? `<span class="nav-badge">${it.badge}</span>` : ''}</button>`;
  }).join('');

  nav.querySelectorAll('.nav-item').forEach(btn => {
    btn.onclick = () => {
      document.getElementById('sidebar')?.classList.remove('open');
      document.getElementById('sidebar-overlay')?.classList.remove('open');
      navigate(btn.dataset.route);
    };
  });
}

async function loadNotificationsPopover(pop) {
  const list = await api('/api/notifications');
  pop.innerHTML = `
    <div class="notif-head">
      <strong class="small">Notifications</strong>
      <button class="btn btn-ghost btn-sm" id="btn-read-all">Mark all read</button>
    </div>
    <div class="notif-list">
      ${list.map(n => {
        const col = n.type === 'success' ? 'var(--success)' : n.type === 'warning' ? 'var(--warning)' : n.type === 'danger' ? 'var(--danger)' : 'var(--primary)';
        return `
          <div class="notif-item ${n.isRead ? '' : 'unread'}" data-nid="${n.id}" data-eid="${n.relatedEntityId || ''}">
            <span class="notif-indicator" style="background:${col};opacity:${n.isRead ? 0.25 : 1};"></span>
            <div>
              <div class="bold small">${esc(n.title)}</div>
              <div class="xs secondary">${esc(n.message)}</div>
              <div class="xs muted mt-1">${fmtDateTime(n.createdAt)}</div>
            </div>
          </div>
        `;
      }).join('') || `<div class="empty-state small">You're all caught up!</div>`}
    </div>
  `;
  pop.querySelector('#btn-read-all').onclick = async () => {
    await api('/api/notifications/read-all', { method: 'POST' });
    state.unreadNotifications = 0; updateChrome(); loadNotificationsPopover(pop);
  };
  pop.querySelectorAll('.notif-item').forEach(el => {
    el.onclick = async () => {
      await api(`/api/notifications/${el.dataset.nid}/read`, { method: 'POST' });
      await refreshBadges();
      pop.classList.add('hidden'); state.notifOpen = false;
      if (el.dataset.eid) openRequestDetailDrawer(ctx, Number(el.dataset.eid));
    };
  });
}

async function refreshBadges() {
  try {
    const me = await api('/api/auth/me');
    state.unreadNotifications = me.unreadNotifications;
    state.pendingApprovals = me.pendingApprovals;
    updateChrome();
  } catch { }
}

const ROUTE_META = {
  dashboard: ['Dashboard', 'Your leave overview & team status'],
  'my-leave': ['My Leave', 'Balances, request history, and balance ledger'],
  calendar: ['Team Calendar', 'Month grid, Gantt timeline & public holidays'],
  approvals: ['Approvals', 'Review and action team leave requests'],
  reports: ['Reports & Analytics', 'Trends, utilization, and payroll exports'],
  admin: ['HR Administration', 'Employees, policies, holidays, carry-over & backups'],
  profile: ['Profile & Security', 'Personal details and password settings']
};

function navigate(route) {
  if (!ROUTE_META[route]) route = 'dashboard';
  if (route === 'admin' && state.user.role !== 'HRAdmin') route = 'dashboard';
  if ((route === 'approvals' || route === 'reports') && state.user.role === 'Employee') route = 'dashboard';
  state.route = route;
  location.hash = `#/${route}`;
  const [title, sub] = ROUTE_META[route];
  document.getElementById('page-title').textContent = title;
  document.getElementById('page-subtitle').textContent = sub;
  updateChrome();
  renderRoute();
}

async function renderRoute() {
  const container = document.getElementById('page-content');
  if (!container) return;
  container.innerHTML = `<div class="empty-state"><div class="spinner"></div></div>`;
  try {
    if (state.route === 'dashboard') await renderDashboard(container);
    else if (state.route === 'my-leave') await renderMyLeave(container);
    else if (state.route === 'calendar') await renderCalendarView(container, ctx);
    else if (state.route === 'approvals') await renderApprovalsView(container, ctx);
    else if (state.route === 'reports') await renderReportsView(container, ctx);
    else if (state.route === 'admin') await renderAdminView(container, ctx);
    else if (state.route === 'profile') await renderProfile(container);
  } catch (e) {
    container.innerHTML = `<div class="alert alert-danger">${esc(e.message)}</div>`;
  }
}

// === DASHBOARD ===
async function renderDashboard(container) {
  const d = await api('/api/dashboard');
  const isMgr = d.role === 'Manager' || d.role === 'HRAdmin';

  container.innerHTML = `
    <div class="flex-col gap-5">
      ${isMgr && d.pendingForMe.length > 0 ? `
        <div class="alert alert-warning">
          <div class="flex items-center gap-2">${icon('alertTriangle')} <span>You have <strong>${d.stats.pendingApprovalsCount}</strong> leave request(s) awaiting your approval.</span></div>
          <button class="btn btn-primary btn-sm" id="dash-go-approvals">Review Approvals</button>
        </div>
      ` : ''}

      <div class="grid-4">
        <div class="kpi-card">
          <div>
            <div class="kpi-label">Annual Leave Available</div>
            <div class="kpi-value">${fmtDays(d.stats.myAnnualRemaining)}d</div>
            <div class="kpi-sub">${d.stats.myPendingCount} request(s) pending</div>
          </div>
          <div class="kpi-icon" style="background:var(--primary-soft);color:var(--primary);">${icon('calendar')}</div>
        </div>
        <div class="kpi-card">
          <div>
            <div class="kpi-label">On Leave Today</div>
            <div class="kpi-value">${d.stats.onLeaveTodayCount}</div>
            <div class="kpi-sub">of ${d.stats.activeEmployees} active staff</div>
          </div>
          <div class="kpi-icon" style="background:var(--info-soft);color:var(--info);">${icon('users')}</div>
        </div>
        <div class="kpi-card">
          <div>
            <div class="kpi-label">${isMgr ? 'Pending Approvals' : 'Upcoming Holiday'}</div>
            <div class="kpi-value">${isMgr ? d.stats.pendingApprovalsCount : (d.upcomingHolidays[0] ? `${d.upcomingHolidays[0].daysAway}d` : '—')}</div>
            <div class="kpi-sub">${isMgr ? 'requires review' : esc(d.upcomingHolidays[0]?.name || 'None scheduled')}</div>
          </div>
          <div class="kpi-icon" style="background:var(--warning-soft);color:var(--warning);">${icon('clock')}</div>
        </div>
        <div class="kpi-card">
          <div>
            <div class="kpi-label">Org Annual Utilization</div>
            <div class="kpi-value">${d.stats.avgAnnualUtilization}%</div>
            <div class="kpi-sub">year-to-date used</div>
          </div>
          <div class="kpi-icon" style="background:var(--success-soft);color:var(--success);">${icon('barChart')}</div>
        </div>
      </div>

      <div>
        <div class="flex items-center justify-between mb-3">
          <h3>My Leave Balances</h3>
          <button class="btn btn-ghost btn-sm" id="dash-view-ledger">View full ledger →</button>
        </div>
        <div class="grid-4">
          ${d.myBalances.slice(0, 4).map(b => {
            const pct = b.totalEntitled > 0 ? Math.min(100, (b.usedDays / b.totalEntitled) * 100) : 0;
            const pPct = b.totalEntitled > 0 ? Math.min(100 - pct, (b.pendingDays / b.totalEntitled) * 100) : 0;
            return `
              <div class="balance-card">
                <div class="balance-bar-top" style="background:${esc(b.color)}"></div>
                <div class="flex items-center justify-between">
                  <span class="bold small">${esc(b.leaveTypeName)}</span>
                  <span class="xs muted">${fmtDays(b.totalEntitled)}d/yr</span>
                </div>
                <div class="flex items-center justify-between" style="align-items:baseline;">
                  <span style="font-size:26px;font-weight:800;letter-spacing:-0.03em;" class="tabular">${fmtDays(b.availableDays)}</span>
                  <span class="xs muted">days available</span>
                </div>
                <div class="progress-track">
                  <div class="progress-fill" style="width:${pct}%;background:${esc(b.color)}"></div>
                  <div class="progress-fill" style="width:${pPct}%;background:var(--warning);opacity:0.65;"></div>
                </div>
                <div class="flex justify-between xs muted tabular">
                  <span>Used: ${fmtDays(b.usedDays)}d</span>
                  <span>Pending: ${fmtDays(b.pendingDays)}d</span>
                </div>
              </div>
            `;
          }).join('')}
        </div>
      </div>

      <div class="grid-2-1">
        <div class="flex-col gap-4">
          ${isMgr && d.pendingForMe.length > 0 ? `
          <div class="card">
            <div class="card-header">
              <h3>Quick Approvals</h3>
              <button class="btn btn-ghost btn-sm" id="dash-all-app">Open queue →</button>
            </div>
            <div class="table-wrap">
              <table>
                <tbody>
                  ${d.pendingForMe.map(p => `
                    <tr class="clickable-row" data-open="${p.id}">
                      <td><div class="flex items-center gap-2">${avatarHtml(p.employeeName, p.avatarColor, 'avatar-sm')}<div><div class="bold small">${esc(p.employeeName)}</div><div class="xs muted">${esc(p.departmentName)}</div></div></div></td>
                      <td><span class="type-pill small"><span class="type-dot" style="background:${esc(p.color)}"></span>${esc(p.leaveTypeName)}</span></td>
                      <td class="small tabular">${fmtDate(p.startDate)} (${fmtDays(p.totalDays)}d)</td>
                      <td onclick="event.stopPropagation()" class="flex justify-end gap-1">
                        <button class="btn btn-success-soft btn-sm" data-qa="${p.id}">${icon('check')}</button>
                        <button class="btn btn-danger-soft btn-sm" data-qr="${p.id}">${icon('x')}</button>
                      </td>
                    </tr>
                  `).join('')}
                </tbody>
              </table>
            </div>
          </div>` : ''}

          <div class="card">
            <div class="card-header"><h3>Organization Leave Trend</h3><span class="xs muted">Approved days by month</span></div>
            <div class="card-body">${renderBarChart(d.monthlyTrend, { height: 200 })}</div>
          </div>

          <div class="card">
            <div class="card-header"><h3>My Recent Requests</h3><button class="btn btn-ghost btn-sm" id="dash-my-req">See all →</button></div>
            <div class="table-wrap">
              <table>
                <tbody>
                  ${d.myRecent.map(r => `
                    <tr class="clickable-row" data-open="${r.id}">
                      <td class="tabular small bold">${esc(r.requestNumber)}</td>
                      <td><span class="type-pill small"><span class="type-dot" style="background:${esc(r.color)}"></span>${esc(r.leaveTypeName)}</span></td>
                      <td class="small tabular">${fmtDate(r.startDate)} – ${fmtDate(r.endDate)} (${fmtDays(r.totalDays)}d)</td>
                      <td style="text-align:right;">${statusBadge(r.status)}</td>
                    </tr>
                  `).join('') || `<tr><td colspan="4" class="empty-state small">No requests yet. Click "Request Leave" to get started.</td></tr>`}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div class="flex-col gap-4">
          <div class="card">
            <div class="card-header"><h3>Who's Out Today</h3><span class="badge badge-draft">${d.onLeaveToday.length}</span></div>
            <div class="card-body flex-col gap-3">
              ${d.onLeaveToday.map(o => `
                <div class="flex items-center justify-between gap-2">
                  <div class="flex items-center gap-2">
                    ${avatarHtml(o.employeeName, o.avatarColor, 'avatar-sm')}
                    <div><div class="bold small">${esc(o.employeeName)}</div><div class="xs muted">${esc(o.departmentName)} · ${esc(o.leaveTypeName)}</div></div>
                  </div>
                  <span class="xs muted">Back ${fmtDate(o.returnDate).slice(0, 6)}</span>
                </div>
              `).join('') || `<p class="small muted">Full team is in today! 🎉</p>`}
            </div>
          </div>

          <div class="card">
            <div class="card-header"><h3>Upcoming Public Holidays</h3></div>
            <div class="card-body flex-col gap-3">
              ${d.upcomingHolidays.map(h => `
                <div class="flex items-center justify-between gap-2">
                  <div><div class="bold small">${esc(h.name)}</div><div class="xs muted">${fmtDate(h.date)}</div></div>
                  <span class="badge badge-draft tabular">${h.daysAway === 0 ? 'Today' : `in ${h.daysAway}d`}</span>
                </div>
              `).join('') || `<p class="small muted">No upcoming holidays configured.</p>`}
            </div>
          </div>
        </div>
      </div>
    </div>
  `;

  container.querySelector('#dash-go-approvals')?.addEventListener('click', () => navigate('approvals'));
  container.querySelector('#dash-all-app')?.addEventListener('click', () => navigate('approvals'));
  container.querySelector('#dash-my-req')?.addEventListener('click', () => navigate('my-leave'));
  container.querySelector('#dash-view-ledger')?.addEventListener('click', () => { state.myLeaveTab = 'ledger'; navigate('my-leave'); });
  container.querySelectorAll('[data-open]').forEach(el => el.onclick = () => openRequestDetailDrawer(ctx, Number(el.dataset.open)));
  container.querySelectorAll('[data-qa]').forEach(b => b.onclick = async () => {
    try { await api(`/api/leave/requests/${b.dataset.qa}/approve`, { method: 'POST', body: { comment: 'Approved' } }); toast('Approved!', 'success'); await refreshBadges(); renderDashboard(container); } catch (e) { toast(e.message, 'error'); }
  });
  container.querySelectorAll('[data-qr]').forEach(b => b.onclick = async () => {
    const c = prompt('Reason for rejection:'); if (!c) return;
    try { await api(`/api/leave/requests/${b.dataset.qr}/reject`, { method: 'POST', body: { comment: c } }); toast('Rejected.', 'info'); await refreshBadges(); renderDashboard(container); } catch (e) { toast(e.message, 'error'); }
  });
}

// === MY LEAVE (Balances + Requests + Ledger) ===
async function renderMyLeave(container) {
  const [balances, requests, ledger] = await Promise.all([
    api('/api/leave/balances'),
    api('/api/leave/requests?scope=my'),
    api('/api/leave/balances/transactions')
  ]);
  const tab = state.myLeaveTab || 'requests';

  container.innerHTML = `
    <div class="grid-3 mb-4">
      ${balances.filter(b => b.deductsFromBalance).map(b => `
        <div class="balance-card">
          <div class="balance-bar-top" style="background:${esc(b.color)}"></div>
          <div class="flex justify-between items-center">
            <span class="bold">${esc(b.leaveTypeName)}</span>
            <span class="badge badge-draft">${b.isPaid ? 'Paid' : 'Unpaid'}</span>
          </div>
          <div class="flex justify-between items-center" style="align-items:baseline;">
            <span class="kpi-value" style="margin:0;">${fmtDays(b.availableDays)} <span class="small muted" style="font-weight:500;">avail</span></span>
            <span class="xs muted tabular">Total: ${fmtDays(b.totalEntitled)}d</span>
          </div>
          <div class="flex justify-between xs muted tabular" style="padding-top:6px;border-top:1px solid var(--border);">
            <span>Alloc: ${fmtDays(b.allocatedDays)}d</span>
            <span>Carry: ${fmtDays(b.carriedOverDays)}d</span>
            <span>Used: ${fmtDays(b.usedDays)}d</span>
            <span>Pend: ${fmtDays(b.pendingDays)}d</span>
          </div>
        </div>
      `).join('')}
    </div>

    <div class="card">
      <div class="card-header flex-wrap gap-3">
        <div class="tabs">
          <button class="tab-btn ${tab === 'requests' ? 'active' : ''}" id="ml-req">My Requests (${requests.length})</button>
          <button class="tab-btn ${tab === 'ledger' ? 'active' : ''}" id="ml-led">Balance Ledger</button>
        </div>
        <button class="btn btn-primary btn-sm" id="ml-new">${icon('plus')} Request Leave</button>
      </div>
      <div class="table-wrap">
        ${tab === 'requests' ? `
          <table>
            <thead><tr><th>Request #</th><th>Leave Type</th><th>Dates</th><th>Days</th><th>Status</th><th>Approver</th><th></th></tr></thead>
            <tbody>
              ${requests.map(r => `
                <tr class="clickable-row" data-open="${r.id}">
                  <td class="tabular bold small">${esc(r.requestNumber)}</td>
                  <td><span class="type-pill"><span class="type-dot" style="background:${esc(r.leaveTypeColor)}"></span>${esc(r.leaveTypeName)}</span></td>
                  <td class="tabular small">${fmtDate(r.startDate)} – ${fmtDate(r.endDate)}${r.halfDayMode !== 'None' ? `<div class="xs muted">${esc(r.halfDayMode)}</div>` : ''}</td>
                  <td class="tabular bold">${fmtDays(r.totalDays)}d</td>
                  <td>${statusBadge(r.status)}</td>
                  <td class="small muted">${esc(r.approverName || '—')}</td>
                  <td style="text-align:right;"><button class="btn btn-ghost btn-sm" data-open="${r.id}">Details</button></td>
                </tr>
              `).join('') || `<tr><td colspan="7" class="empty-state">No leave requests yet.</td></tr>`}
            </tbody>
          </table>
        ` : `
          <table>
            <thead><tr><th>Date</th><th>Leave Type</th><th>Event</th><th>Change</th><th>Reason</th><th>By</th></tr></thead>
            <tbody>
              ${ledger.map(t => `
                <tr>
                  <td class="tabular small muted">${fmtDateTime(t.createdAt)}</td>
                  <td><span class="type-pill small"><span class="type-dot" style="background:${esc(t.leaveTypeColor)}"></span>${esc(t.leaveTypeName)}</span></td>
                  <td><span class="badge badge-draft">${esc(t.transactionType)}</span></td>
                  <td class="tabular bold" style="color:${t.daysDelta > 0 ? 'var(--success)' : t.daysDelta < 0 ? 'var(--danger)' : 'var(--text-muted)'}">${t.daysDelta > 0 ? '+' : ''}${fmtDays(t.daysDelta)}d</td>
                  <td class="small">${esc(t.reason)}</td>
                  <td class="small muted">${esc(t.actorName)}</td>
                </tr>
              `).join('') || `<tr><td colspan="6" class="empty-state">No balance transactions recorded yet.</td></tr>`}
            </tbody>
          </table>
        `}
      </div>
    </div>
  `;

  container.querySelector('#ml-req').onclick = () => { state.myLeaveTab = 'requests'; renderMyLeave(container); };
  container.querySelector('#ml-led').onclick = () => { state.myLeaveTab = 'ledger'; renderMyLeave(container); };
  container.querySelector('#ml-new').onclick = () => openRequestLeaveModal(ctx);
  container.querySelectorAll('[data-open]').forEach(el => el.onclick = () => openRequestDetailDrawer(ctx, Number(el.dataset.open)));
}

// === PROFILE & SECURITY ===
async function renderProfile(container) {
  const u = state.user;
  container.innerHTML = `
    <div class="grid-2">
      <div class="card">
        <div class="card-header"><h3>My Profile</h3></div>
        <div class="card-body">
          <div class="flex items-center gap-4 mb-4">
            ${avatarHtml(u.fullName, u.avatarColor, 'avatar-lg')}
            <div>
              <h3>${esc(u.fullName)}</h3>
              <div class="small muted">${esc(u.email)} · ${esc(u.employeeCode)}</div>
              <div class="mt-1">${roleBadge(u.role)} <span class="xs muted" style="margin-left:6px;">${esc(u.departmentName || 'Unassigned')}</span></div>
            </div>
          </div>
          <form id="prof-form" class="flex-col gap-3">
            <div class="form-group"><label class="form-label">Full Name</label><input class="input" name="fullName" value="${esc(u.fullName)}" required /></div>
            <div class="form-group"><label class="form-label">Job Title</label><input class="input" name="jobTitle" value="${esc(u.jobTitle || '')}" /></div>
            <div class="form-group"><label class="form-label">Phone</label><input class="input" name="phone" value="${esc(u.phone || '')}" /></div>
            <div class="form-group"><label class="form-label">Line Manager</label><input class="input" value="${esc(u.managerName || 'None assigned')}" disabled /></div>
            <div class="flex justify-end"><button class="btn btn-primary" type="submit">Update Profile</button></div>
          </form>
        </div>
      </div>

      <div class="card">
        <div class="card-header"><h3>Change Password</h3></div>
        <div class="card-body">
          <form id="pw-form" class="flex-col gap-3">
            <div class="form-group"><label class="form-label">Current Password</label><input class="input" type="password" name="currentPassword" required /></div>
            <div class="form-group"><label class="form-label">New Password (min 8 characters)</label><input class="input" type="password" name="newPassword" minlength="8" required /></div>
            <div class="form-group"><label class="form-label">Confirm New Password</label><input class="input" type="password" name="confirm" minlength="8" required /></div>
            <div class="flex justify-end"><button class="btn btn-primary" type="submit">Update Password</button></div>
          </form>
        </div>
      </div>
    </div>
  `;

  container.querySelector('#prof-form').onsubmit = async (e) => {
    e.preventDefault();
    const f = new FormData(e.target);
    try {
      const res = await api('/api/auth/profile', { method: 'PUT', body: { fullName: f.get('fullName'), jobTitle: f.get('jobTitle'), phone: f.get('phone'), preferredTheme: localStorage.getItem('lf_theme') || 'light' } });
      state.user = res.user; updateChrome(); toast('Profile updated!', 'success');
    } catch (err) { toast(err.message, 'error'); }
  };

  container.querySelector('#pw-form').onsubmit = async (e) => {
    e.preventDefault();
    const f = new FormData(e.target);
    if (f.get('newPassword') !== f.get('confirm')) return toast('Passwords do not match.', 'warning');
    try {
      await api('/api/auth/change-password', { method: 'POST', body: { currentPassword: f.get('currentPassword'), newPassword: f.get('newPassword') } });
      toast('Password updated successfully!', 'success'); e.target.reset();
    } catch (err) { toast(err.message, 'error'); }
  };
}

boot();
