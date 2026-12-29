import { api, toast, esc, fmtDate, fmtDateTime, fmtDays, roleBadge, avatarHtml, icon, todayIso } from './api.js';

export async function renderAdminView(container, ctx) {
  const tab = ctx.adminTab || 'employees';
  const tabs = [
    { id: 'employees', label: 'Employees' },
    { id: 'departments', label: 'Departments' },
    { id: 'types', label: 'Leave Policies' },
    { id: 'balances', label: 'Balances & Carry-Over' },
    { id: 'holidays', label: 'Holidays & Blackouts' },
    { id: 'audit', label: 'Audit Log' },
    { id: 'settings', label: 'Settings & Backup' }
  ];

  container.innerHTML = `
    <div class="flex items-center justify-between flex-wrap gap-3 mb-4">
      <div class="tabs" id="admin-tabs">
        ${tabs.map(t => `<button class="tab-btn ${tab === t.id ? 'active' : ''}" data-tab="${t.id}">${esc(t.label)}</button>`).join('')}
      </div>
    </div>
    <div id="admin-panel"><div class="empty-state"><div class="spinner"></div></div></div>
  `;

  container.querySelectorAll('#admin-tabs .tab-btn').forEach(btn => {
    btn.addEventListener('click', () => {
      ctx.adminTab = btn.dataset.tab;
      renderAdminView(container, ctx);
    });
  });

  const panel = container.querySelector('#admin-panel');
  try {
    if (tab === 'employees') await renderEmployeesTab(panel, ctx);
    else if (tab === 'departments') await renderDepartmentsTab(panel, ctx);
    else if (tab === 'types') await renderLeaveTypesTab(panel, ctx);
    else if (tab === 'balances') await renderBalancesTab(panel, ctx);
    else if (tab === 'holidays') await renderHolidaysTab(panel, ctx);
    else if (tab === 'audit') await renderAuditTab(panel, ctx);
    else if (tab === 'settings') await renderSettingsTab(panel, ctx);
  } catch (err) {
    panel.innerHTML = `<div class="alert alert-danger">${esc(err.message)}</div>`;
  }
}

async function renderEmployeesTab(panel, ctx) {
  const [users, depts] = await Promise.all([
    api('/api/admin/users?includeInactive=true'),
    api('/api/departments')
  ]);

  panel.innerHTML = `
    <div class="card">
      <div class="card-header flex-wrap">
        <div>
          <h3>Employees (${users.length})</h3>
          <p class="small muted">Manage accounts, roles, managers, or bulk import from legacy Excel CSV.</p>
        </div>
        <div class="flex gap-2 flex-wrap">
          <button class="btn btn-secondary btn-sm" id="btn-import-csv">${icon('upload')} Import CSV</button>
          <button class="btn btn-primary btn-sm" id="btn-add-emp">${icon('plus')} Add Employee</button>
        </div>
      </div>
      <div class="card-body" style="padding-bottom:12px;">
        <div class="filter-bar">
          <input type="text" class="input input-inline" id="emp-search" placeholder="Search name, email, code…" style="min-width:240px;" />
          <select class="select input-inline" id="emp-dept">
            <option value="">All Departments</option>
            ${depts.map(d => `<option value="${d.id}">${esc(d.name)}</option>`).join('')}
          </select>
        </div>
      </div>
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Employee</th><th>Code</th><th>Role</th><th>Department</th><th>Line Manager</th><th>Status</th><th></th>
            </tr>
          </thead>
          <tbody id="emp-tbody"></tbody>
        </table>
      </div>
    </div>
  `;

  function drawRows() {
    const q = panel.querySelector('#emp-search').value.trim().toLowerCase();
    const dId = panel.querySelector('#emp-dept').value;
    const filtered = users.filter(u =>
      (!dId || String(u.departmentId) === dId) &&
      (!q || u.fullName.toLowerCase().includes(q) || u.email.toLowerCase().includes(q) || u.employeeCode.toLowerCase().includes(q))
    );
    panel.querySelector('#emp-tbody').innerHTML = filtered.map(u => `
      <tr>
        <td>
          <div class="flex items-center gap-2">
            ${avatarHtml(u.fullName, u.avatarColor, 'avatar-sm')}
            <div>
              <div class="bold">${esc(u.fullName)}</div>
              <div class="xs muted">${esc(u.email)} · ${esc(u.jobTitle)}</div>
            </div>
          </div>
        </td>
        <td class="tabular small bold nowrap">${esc(u.employeeCode)}</td>
        <td>${roleBadge(u.role)}</td>
        <td>${esc(u.departmentName || '—')}</td>
        <td class="small secondary">${esc(u.managerName || '—')}</td>
        <td>${u.isActive ? '<span class="badge badge-approved">Active</span>' : '<span class="badge badge-draft">Inactive</span>'}</td>
        <td class="flex justify-end gap-1">
          <button class="btn btn-ghost btn-sm" data-edit="${u.id}" title="Edit">${icon('edit')}</button>
          <button class="btn btn-ghost btn-sm" data-reset="${u.id}" title="Reset Password">${icon('shield')}</button>
        </td>
      </tr>
    `).join('') || `<tr><td colspan="7" class="empty-state">No employees match your filters.</td></tr>`;

    panel.querySelectorAll('[data-edit]').forEach(b => {
      b.onclick = () => openEmployeeModal(ctx, users.find(x => x.id == b.dataset.edit), users, depts, () => renderEmployeesTab(panel, ctx));
    });
    panel.querySelectorAll('[data-reset]').forEach(b => {
      b.onclick = () => openResetPasswordModal(ctx, users.find(x => x.id == b.dataset.reset));
    });
  }

  drawRows();
  panel.querySelector('#emp-search').oninput = drawRows;
  panel.querySelector('#emp-dept').onchange = drawRows;
  panel.querySelector('#btn-add-emp').onclick = () => openEmployeeModal(ctx, null, users, depts, () => renderEmployeesTab(panel, ctx));
  panel.querySelector('#btn-import-csv').onclick = () => openCsvImportModal(ctx, () => renderEmployeesTab(panel, ctx));
}

function openEmployeeModal(ctx, existing, users, depts, onDone) {
  const isEdit = !!existing;
  const managers = users.filter(u => u.isActive && u.id !== existing?.id);
  ctx.openModal({
    title: isEdit ? `Edit ${existing.fullName}` : 'Add New Employee',
    body: `
      <form id="emp-form" class="flex-col gap-3">
        <div class="form-grid">
          <div class="form-group">
            <label class="form-label">Full Name *</label>
            <input class="input" name="fullName" required value="${esc(existing?.fullName || '')}" />
          </div>
          <div class="form-group">
            <label class="form-label">Employee Code ${isEdit ? '' : '(optional)'}</label>
            <input class="input" name="employeeCode" value="${esc(existing?.employeeCode || '')}" ${isEdit ? 'disabled' : ''} placeholder="Auto (e.g. EMP-011)" />
          </div>
        </div>
        <div class="form-grid">
          <div class="form-group">
            <label class="form-label">Work Email *</label>
            <input class="input" type="email" name="email" required value="${esc(existing?.email || '')}" />
          </div>
          <div class="form-group">
            <label class="form-label">Role *</label>
            <select class="select" name="role">
              <option value="Employee" ${existing?.role === 'Employee' ? 'selected' : ''}>Employee</option>
              <option value="Manager" ${existing?.role === 'Manager' ? 'selected' : ''}>Manager</option>
              <option value="HRAdmin" ${existing?.role === 'HRAdmin' ? 'selected' : ''}>HR Admin</option>
            </select>
          </div>
        </div>
        <div class="form-grid">
          <div class="form-group">
            <label class="form-label">Job Title</label>
            <input class="input" name="jobTitle" value="${esc(existing?.jobTitle || '')}" />
          </div>
          <div class="form-group">
            <label class="form-label">Phone</label>
            <input class="input" name="phone" value="${esc(existing?.phone || '')}" />
          </div>
        </div>
        <div class="form-grid">
          <div class="form-group">
            <label class="form-label">Department</label>
            <select class="select" name="departmentId">
              <option value="">None</option>
              ${depts.map(d => `<option value="${d.id}" ${existing?.departmentId === d.id ? 'selected' : ''}>${esc(d.name)}</option>`).join('')}
            </select>
          </div>
          <div class="form-group">
            <label class="form-label">Line Manager</label>
            <select class="select" name="managerId">
              <option value="">None</option>
              ${managers.map(m => `<option value="${m.id}" ${existing?.managerId === m.id ? 'selected' : ''}>${esc(m.fullName)} (${esc(m.role)})</option>`).join('')}
            </select>
          </div>
        </div>
        <div class="form-grid">
          <div class="form-group">
            <label class="form-label">Start Date</label>
            <input class="input" type="date" name="startDate" value="${esc(existing?.startDate || todayIso())}" />
          </div>
          <div class="form-group">
            <label class="form-label">Employment Type</label>
            <select class="select" name="employmentType">
              <option ${existing?.employmentType === 'Full-Time' ? 'selected' : ''}>Full-Time</option>
              <option ${existing?.employmentType === 'Part-Time' ? 'selected' : ''}>Part-Time</option>
              <option ${existing?.employmentType === 'Contract' ? 'selected' : ''}>Contract</option>
            </select>
          </div>
        </div>
        ${!isEdit ? `
        <div class="form-group">
          <label class="form-label">Initial Password *</label>
          <input class="input" type="password" name="password" required minlength="8" value="Welcome123!" />
          <span class="form-hint">Minimum 8 characters. Employee can change it after signing in.</span>
        </div>` : `
        <label class="flex items-center gap-2 small bold">
          <input type="checkbox" name="isActive" ${existing.isActive ? 'checked' : ''} /> Account is active (can sign in)
        </label>`}
      </form>
    `,
    footer: `
      <button class="btn btn-secondary" data-close>Cancel</button>
      <button class="btn btn-primary" id="emp-save">${isEdit ? 'Save Changes' : 'Create Employee'}</button>
    `
  });

  document.getElementById('emp-save').onclick = async () => {
    const f = new FormData(document.getElementById('emp-form'));
    const payload = {
      employeeCode: f.get('employeeCode') || '',
      fullName: f.get('fullName'),
      email: f.get('email'),
      role: f.get('role'),
      jobTitle: f.get('jobTitle') || '',
      phone: f.get('phone') || null,
      employmentType: f.get('employmentType'),
      startDate: f.get('startDate'),
      departmentId: f.get('departmentId') ? Number(f.get('departmentId')) : null,
      managerId: f.get('managerId') ? Number(f.get('managerId')) : null,
      password: f.get('password') || '',
      isActive: f.get('isActive') === 'on'
    };
    try {
      if (isEdit) await api(`/api/admin/users/${existing.id}`, { method: 'PUT', body: payload });
      else await api('/api/admin/users', { method: 'POST', body: payload });
      toast(isEdit ? 'Employee updated.' : 'Employee created.', 'success');
      ctx.closeModal();
      onDone();
    } catch (e) { toast(e.message, 'error'); }
  };
}

function openResetPasswordModal(ctx, user) {
  ctx.openModal({
    title: `Reset Password — ${user.fullName}`,
    body: `
      <div class="form-group">
        <label class="form-label">New Password</label>
        <input class="input" type="password" id="reset-pw" minlength="8" placeholder="Minimum 8 characters" />
      </div>
    `,
    footer: `
      <button class="btn btn-secondary" data-close>Cancel</button>
      <button class="btn btn-danger" id="btn-do-reset">Reset Password</button>
    `
  });
  document.getElementById('btn-do-reset').onclick = async () => {
    try {
      await api(`/api/admin/users/${user.id}/reset-password`, { method: 'POST', body: { newPassword: document.getElementById('reset-pw').value } });
      toast('Password reset successfully.', 'success');
      ctx.closeModal();
    } catch (e) { toast(e.message, 'error'); }
  };
}

function openCsvImportModal(ctx, onDone) {
  ctx.openModal({
    title: 'Bulk Import Employees (CSV)',
    body: `
      <div class="alert alert-info">
        <div>
          <strong>Legacy migration helper:</strong> Export your existing staff spreadsheet as CSV using these columns:<br/>
          <code class="xs">EmployeeCode,FullName,Email,Role,JobTitle,DepartmentCode,AnnualOpeningBalance</code>
        </div>
      </div>
      <div class="form-group">
        <label class="form-label">Select CSV File</label>
        <input type="file" class="input" id="csv-file" accept=".csv,text/csv" />
      </div>
      <button class="btn btn-secondary btn-sm" id="btn-dl-template" style="align-self:flex-start;">${icon('download')} Download Sample Template</button>
      <div id="csv-result"></div>
    `,
    footer: `
      <button class="btn btn-secondary" data-close>Close</button>
      <button class="btn btn-primary" id="btn-upload-csv">${icon('upload')} Run Import</button>
    `
  });

  document.getElementById('btn-dl-template').onclick = () => {
    const sample = 'EmployeeCode,FullName,Email,Role,JobTitle,DepartmentCode,AnnualOpeningBalance\nEMP-099,Jane Doe,jane.doe@company.local,Employee,Analyst,FIN,18\n';
    const blob = new Blob([sample], { type: 'text/csv' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = 'leaveflow-import-template.csv';
    a.click();
  };

  document.getElementById('btn-upload-csv').onclick = async () => {
    const file = document.getElementById('csv-file').files[0];
    if (!file) return toast('Please choose a CSV file.', 'warning');
    const fd = new FormData();
    fd.append('file', file);
    try {
      const res = await api('/api/admin/users/import-csv', { method: 'POST', body: fd });
      document.getElementById('csv-result').innerHTML = `
        <div class="alert alert-success mt-2">
          <div><strong>Imported ${res.imported} employee(s).</strong> ${esc(res.defaultPasswordNote)}
          ${res.skipped?.length ? `<div class="xs mt-1">Skipped: ${res.skipped.map(esc).join(' | ')}</div>` : ''}</div>
        </div>
      `;
      onDone();
    } catch (e) { toast(e.message, 'error'); }
  };
}

async function renderDepartmentsTab(panel, ctx) {
  const [depts, users] = await Promise.all([api('/api/departments'), api('/api/admin/users?includeInactive=false')]);
  panel.innerHTML = `
    <div class="card">
      <div class="card-header">
        <h3>Departments (${depts.length})</h3>
        <button class="btn btn-primary btn-sm" id="btn-add-dept">${icon('plus')} Add Department</button>
      </div>
      <div class="table-wrap">
        <table>
          <thead><tr><th>Name</th><th>Code</th><th>Head</th><th>Min Coverage</th><th>Headcount</th><th></th></tr></thead>
          <tbody>
            ${depts.map(d => `
              <tr>
                <td><div class="bold">${esc(d.name)}</div><div class="xs muted">${esc(d.description || '')}</div></td>
                <td class="bold small">${esc(d.code)}</td>
                <td>${esc(d.headName || '—')}</td>
                <td class="tabular">${d.minCoveragePercent}%</td>
                <td class="tabular bold">${d.employeeCount}</td>
                <td style="text-align:right;"><button class="btn btn-ghost btn-sm" data-edit-dept="${d.id}">${icon('edit')}</button></td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>
    </div>
  `;
  const openDeptModal = (dept) => {
    ctx.openModal({
      title: dept ? `Edit ${dept.name}` : 'New Department',
      body: `
        <form id="dept-form" class="flex-col gap-3">
          <div class="form-grid">
            <div class="form-group"><label class="form-label">Name *</label><input class="input" name="name" required value="${esc(dept?.name || '')}" /></div>
            <div class="form-group"><label class="form-label">Code *</label><input class="input" name="code" required value="${esc(dept?.code || '')}" /></div>
          </div>
          <div class="form-group"><label class="form-label">Description</label><input class="input" name="description" value="${esc(dept?.description || '')}" /></div>
          <div class="form-grid">
            <div class="form-group"><label class="form-label">Department Head</label>
              <select class="select" name="headUserId"><option value="">None</option>
                ${users.map(u => `<option value="${u.id}" ${dept?.headUserId === u.id ? 'selected' : ''}>${esc(u.fullName)}</option>`).join('')}
              </select>
            </div>
            <div class="form-group"><label class="form-label">Min Staffing Coverage (%)</label>
              <input class="input" type="number" min="0" max="100" name="minCoveragePercent" value="${dept?.minCoveragePercent ?? 60}" />
            </div>
          </div>
        </form>
      `,
      footer: `<button class="btn btn-secondary" data-close>Cancel</button><button class="btn btn-primary" id="dept-save">Save</button>`
    });
    document.getElementById('dept-save').onclick = async () => {
      const f = new FormData(document.getElementById('dept-form'));
      const payload = {
        name: f.get('name'), code: f.get('code'), description: f.get('description'),
        headUserId: f.get('headUserId') ? Number(f.get('headUserId')) : null,
        minCoveragePercent: Number(f.get('minCoveragePercent') || 60)
      };
      try {
        if (dept) await api(`/api/admin/departments/${dept.id}`, { method: 'PUT', body: payload });
        else await api('/api/admin/departments', { method: 'POST', body: payload });
        toast('Department saved.', 'success'); ctx.closeModal(); renderDepartmentsTab(panel, ctx);
      } catch (e) { toast(e.message, 'error'); }
    };
  };
  panel.querySelector('#btn-add-dept').onclick = () => openDeptModal(null);
  panel.querySelectorAll('[data-edit-dept]').forEach(b => b.onclick = () => openDeptModal(depts.find(x => x.id == b.dataset.editDept)));
}

async function renderLeaveTypesTab(panel, ctx) {
  const types = await api('/api/leave/types?includeInactive=true');
  panel.innerHTML = `
    <div class="card">
      <div class="card-header">
        <div>
          <h3>Leave Types & Policies</h3>
          <p class="small muted">Configure annual entitlements, carry-over caps, medical note rules, and paid status.</p>
        </div>
        <button class="btn btn-primary btn-sm" id="btn-add-lt">${icon('plus')} New Leave Type</button>
      </div>
      <div class="table-wrap">
        <table>
          <thead><tr><th>Leave Type</th><th>Annual Days</th><th>Max Carry-Over</th><th>Paid</th><th>Half-Day</th><th>Doc Rule</th><th>Status</th><th></th></tr></thead>
          <tbody>
            ${types.map(t => `
              <tr>
                <td>
                  <span class="type-pill bold"><span class="type-dot" style="background:${esc(t.color)}"></span>${esc(t.name)}</span>
                  <div class="xs muted">${esc(t.code)} · ${esc(t.description)}</div>
                </td>
                <td class="tabular bold">${t.deductsFromBalance ? fmtDays(t.defaultDaysPerYear) : 'Unlimited'}</td>
                <td class="tabular">${fmtDays(t.maxCarryOverDays)}d</td>
                <td>${t.isPaid ? '<span class="badge badge-approved">Paid</span>' : '<span class="badge badge-draft">Unpaid</span>'}</td>
                <td>${t.allowsHalfDay ? 'Yes' : 'No'}</td>
                <td class="small">${t.requiresAttachmentAfterDays > 0 ? `After ${t.requiresAttachmentAfterDays}d` : 'Optional'}</td>
                <td>${t.isActive ? '<span class="badge badge-approved">Active</span>' : '<span class="badge badge-draft">Hidden</span>'}</td>
                <td style="text-align:right;"><button class="btn btn-ghost btn-sm" data-edit-lt="${t.id}">${icon('edit')}</button></td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>
    </div>
  `;

  const openTypeModal = (lt) => {
    ctx.openModal({
      title: lt ? `Edit ${lt.name}` : 'Create Leave Type',
      body: `
        <form id="lt-form" class="flex-col gap-3">
          <div class="form-grid">
            <div class="form-group"><label class="form-label">Name *</label><input class="input" name="name" required value="${esc(lt?.name || '')}" /></div>
            <div class="form-group"><label class="form-label">Code *</label><input class="input" name="code" required value="${esc(lt?.code || '')}" ${lt ? 'disabled' : ''} placeholder="e.g. MAT" /></div>
          </div>
          <div class="form-group"><label class="form-label">Description</label><input class="input" name="description" value="${esc(lt?.description || '')}" /></div>
          <div class="form-grid">
            <div class="form-group"><label class="form-label">Default Days / Year</label><input class="input" type="number" step="0.5" min="0" name="defaultDaysPerYear" value="${lt?.defaultDaysPerYear ?? 10}" /></div>
            <div class="form-group"><label class="form-label">Max Carry-Over Days</label><input class="input" type="number" step="0.5" min="0" name="maxCarryOverDays" value="${lt?.maxCarryOverDays ?? 0}" /></div>
          </div>
          <div class="form-grid">
            <div class="form-group"><label class="form-label">Require Attachment After (days)</label><input class="input" type="number" min="0" name="requiresAttachmentAfterDays" value="${lt?.requiresAttachmentAfterDays ?? 0}" /><span class="form-hint">0 = never required</span></div>
            <div class="form-group"><label class="form-label">Calendar Color</label><input class="input" type="color" name="color" value="${esc(lt?.color || '#2563eb')}" style="height:38px;padding:3px;" /></div>
          </div>
          <div class="form-grid">
            <label class="flex items-center gap-2 small"><input type="checkbox" name="isPaid" ${!lt || lt.isPaid ? 'checked' : ''} /> Paid Leave</label>
            <label class="flex items-center gap-2 small"><input type="checkbox" name="requiresApproval" ${!lt || lt.requiresApproval ? 'checked' : ''} /> Requires Manager Approval</label>
            <label class="flex items-center gap-2 small"><input type="checkbox" name="allowsHalfDay" ${!lt || lt.allowsHalfDay ? 'checked' : ''} /> Allow Half-Day</label>
            <label class="flex items-center gap-2 small"><input type="checkbox" name="deductsFromBalance" ${!lt || lt.deductsFromBalance ? 'checked' : ''} /> Track & Deduct Balance</label>
            <label class="flex items-center gap-2 small"><input type="checkbox" name="allowsNegativeBalance" ${lt?.allowsNegativeBalance ? 'checked' : ''} /> Allow Negative Balance</label>
            <label class="flex items-center gap-2 small"><input type="checkbox" name="isActive" ${!lt || lt.isActive ? 'checked' : ''} /> Active</label>
          </div>
        </form>
      `,
      footer: `<button class="btn btn-secondary" data-close>Cancel</button><button class="btn btn-primary" id="lt-save">Save Policy</button>`
    });
    document.getElementById('lt-save').onclick = async () => {
      const f = new FormData(document.getElementById('lt-form'));
      const payload = {
        code: lt?.code || f.get('code'),
        name: f.get('name'),
        description: f.get('description') || '',
        color: f.get('color'),
        defaultDaysPerYear: Number(f.get('defaultDaysPerYear') || 0),
        maxCarryOverDays: Number(f.get('maxCarryOverDays') || 0),
        requiresAttachmentAfterDays: Number(f.get('requiresAttachmentAfterDays') || 0),
        isPaid: f.get('isPaid') === 'on',
        requiresApproval: f.get('requiresApproval') === 'on',
        allowsHalfDay: f.get('allowsHalfDay') === 'on',
        deductsFromBalance: f.get('deductsFromBalance') === 'on',
        allowsNegativeBalance: f.get('allowsNegativeBalance') === 'on',
        isActive: f.get('isActive') === 'on',
        accrualMode: 'UpfrontAnnual',
        sortOrder: lt?.sortOrder ?? types.length + 1
      };
      try {
        if (lt) await api(`/api/admin/leave-types/${lt.id}`, { method: 'PUT', body: payload });
        else await api('/api/admin/leave-types', { method: 'POST', body: payload });
        toast('Leave policy saved.', 'success'); ctx.closeModal(); renderLeaveTypesTab(panel, ctx);
      } catch (e) { toast(e.message, 'error'); }
    };
  };
  panel.querySelector('#btn-add-lt').onclick = () => openTypeModal(null);
  panel.querySelectorAll('[data-edit-lt]').forEach(b => b.onclick = () => openTypeModal(types.find(x => x.id == b.dataset.editLt)));
}

async function renderBalancesTab(panel, ctx) {
  const year = new Date().getFullYear();
  const [data, logs] = await Promise.all([
    api(`/api/admin/balances?year=${year}`),
    api('/api/admin/accrual/logs')
  ]);

  panel.innerHTML = `
    <div class="flex-col gap-4">
      <div class="card">
        <div class="card-header flex-wrap">
          <div>
            <h3>Employee Leave Balances (${data.year})</h3>
            <p class="small muted">Click "Adjust" to add opening balances from legacy systems, bonus days, or payout deductions.</p>
          </div>
          <div class="flex gap-2">
            <a class="btn btn-secondary btn-sm" href="/api/reports/export/balances.csv?year=${year}">${icon('download')} Export CSV</a>
            <button class="btn btn-primary btn-sm" id="btn-carryover">${icon('sliders')} Year-End Carry-Over</button>
          </div>
        </div>
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Employee</th><th>Dept</th>
                ${data.leaveTypes.map(t => `<th style="text-align:center;"><span class="type-dot" style="display:inline-block;background:${esc(t.color)};margin-right:4px;"></span>${esc(t.code)}</th>`).join('')}
                <th></th>
              </tr>
            </thead>
            <tbody>
              ${data.rows.map(r => `
                <tr>
                  <td><div class="bold">${esc(r.fullName)}</div><div class="xs muted">${esc(r.employeeCode)}</div></td>
                  <td class="small">${esc(r.departmentName)}</td>
                  ${r.balances.map(b => `<td class="tabular" style="text-align:center;">
                    <span class="bold" style="color:${b.available <= 2 ? 'var(--danger)' : 'var(--text)'}">${fmtDays(b.available)}</span>
                    <div class="xs muted">${fmtDays(b.used)} used</div>
                  </td>`).join('')}
                  <td style="text-align:right;"><button class="btn btn-secondary btn-sm" data-adj="${r.userId}" data-name="${esc(r.fullName)}">Adjust</button></td>
                </tr>
              `).join('')}
            </tbody>
          </table>
        </div>
      </div>

      ${logs.length ? `
      <div class="card">
        <div class="card-header"><h3>Recent Carry-Over & Accrual Runs</h3></div>
        <div class="table-wrap"><table><thead><tr><th>Type</th><th>Year</th><th>Summary</th><th>Executed By</th><th>Date</th></tr></thead><tbody>
          ${logs.map(l => `<tr><td><span class="badge badge-approved">${esc(l.runType)}</span></td><td class="tabular bold">${l.year}</td><td class="small">${esc(l.summary)}</td><td class="small">${esc(l.executedByName)}</td><td class="small muted">${fmtDateTime(l.executedAt)}</td></tr>`).join('')}
        </tbody></table></div>
      </div>` : ''}
    </div>
  `;

  panel.querySelectorAll('[data-adj]').forEach(btn => {
    btn.onclick = () => {
      ctx.openModal({
        title: `Adjust Balance — ${btn.dataset.name}`,
        body: `
          <form id="adj-form" class="flex-col gap-3">
            <div class="form-grid">
              <div class="form-group">
                <label class="form-label">Leave Type</label>
                <select class="select" name="leaveTypeId">
                  ${data.leaveTypes.map(t => `<option value="${t.id}">${esc(t.name)}</option>`).join('')}
                </select>
              </div>
              <div class="form-group">
                <label class="form-label">Year</label>
                <input class="input" type="number" name="year" value="${year}" />
              </div>
            </div>
            <div class="form-group">
              <label class="form-label">Days Delta (use negative to deduct)</label>
              <input class="input" type="number" step="0.5" name="daysDelta" required placeholder="e.g. 2 or -1.5" />
            </div>
            <div class="form-group">
              <label class="form-label">Audit Reason *</label>
              <textarea class="textarea" name="reason" required placeholder="e.g. Opening balance migrated from legacy HR spreadsheet"></textarea>
            </div>
          </form>
        `,
        footer: `<button class="btn btn-secondary" data-close>Cancel</button><button class="btn btn-primary" id="adj-save">Apply Adjustment</button>`
      });
      document.getElementById('adj-save').onclick = async () => {
        const f = new FormData(document.getElementById('adj-form'));
        try {
          await api('/api/admin/balances/adjust', {
            method: 'POST',
            body: { userId: Number(btn.dataset.adj), leaveTypeId: Number(f.get('leaveTypeId')), year: Number(f.get('year')), daysDelta: Number(f.get('daysDelta')), reason: f.get('reason') }
          });
          toast('Balance adjusted and logged.', 'success'); ctx.closeModal(); renderBalancesTab(panel, ctx);
        } catch (e) { toast(e.message, 'error'); }
      };
    };
  });

  panel.querySelector('#btn-carryover').onclick = async () => {
    const preview = await api(`/api/admin/accrual/carryover-preview?fromYear=${year}&toYear=${year + 1}`);
    ctx.openModal({
      title: `Year-End Carry-Over (${year} → ${year + 1})`,
      large: true,
      body: `
        ${preview.alreadyRun ? `<div class="alert alert-warning">Carry-over for ${year + 1} has already been executed.</div>` :
        `<div class="alert alert-info">Previewing unused days capped by each leave type's Max Carry-Over rule before rolling into <strong>${year + 1}</strong>.</div>`}
        <div class="table-wrap">
          <table>
            <thead><tr><th>Employee</th><th>Type</th><th>Unused</th><th>Max Cap</th><th>Carry Over</th><th>Forfeited</th><th>${year + 1} Total</th></tr></thead>
            <tbody>
              ${preview.items.map(i => `
                <tr>
                  <td class="bold">${esc(i.employeeName)}</td>
                  <td class="small">${esc(i.leaveType)}</td>
                  <td class="tabular">${fmtDays(i.unusedDays)}d</td>
                  <td class="tabular muted">${fmtDays(i.maxCarryOver)}d</td>
                  <td class="tabular bold" style="color:var(--success)">+${fmtDays(i.carryOverDays)}d</td>
                  <td class="tabular" style="color:${i.forfeitedDays > 0 ? 'var(--danger)' : 'var(--text-muted)'}">${fmtDays(i.forfeitedDays)}d</td>
                  <td class="tabular bold">${fmtDays(i.totalNextYear)}d</td>
                </tr>
              `).join('')}
            </tbody>
          </table>
        </div>
      `,
      footer: `<button class="btn btn-secondary" data-close>Close</button>
        ${preview.alreadyRun ? '' : `<button class="btn btn-primary" id="btn-run-co">Execute Carry-Over to ${year + 1}</button>`}`
    });
    const runBtn = document.getElementById('btn-run-co');
    if (runBtn) {
      runBtn.onclick = async () => {
        try {
          const res = await api('/api/admin/accrual/run-carryover', { method: 'POST', body: { fromYear: year, toYear: year + 1 } });
          toast(res.message, 'success'); ctx.closeModal(); renderBalancesTab(panel, ctx);
        } catch (e) { toast(e.message, 'error'); }
      };
    }
  };
}

async function renderHolidaysTab(panel, ctx) {
  const year = ctx.holidayYear || new Date().getFullYear();
  const [holidays, blackouts, depts] = await Promise.all([
    api(`/api/holidays?year=${year}`),
    api('/api/blackouts'),
    api('/api/departments')
  ]);

  panel.innerHTML = `
    <div class="grid-1-1">
      <div class="card">
        <div class="card-header flex-wrap">
          <h3>Public Holidays (${year})</h3>
          <div class="flex gap-2">
            <button class="btn btn-secondary btn-sm" id="btn-preset">Load Preset</button>
            <button class="btn btn-primary btn-sm" id="btn-add-hol">${icon('plus')} Add</button>
          </div>
        </div>
        <div class="card-body" style="padding-bottom:8px;">
          <div class="flex gap-2">
            <button class="btn btn-secondary btn-sm" id="hol-prev">${icon('chevronLeft')}</button>
            <span class="bold" style="padding:5px 10px;">${year}</span>
            <button class="btn btn-secondary btn-sm" id="hol-next">${icon('chevronRight')}</button>
          </div>
        </div>
        <div class="table-wrap">
          <table>
            <thead><tr><th>Date</th><th>Holiday</th><th></th></tr></thead>
            <tbody>
              ${holidays.map(h => `
                <tr>
                  <td class="tabular bold small">${fmtDate(h.date)}</td>
                  <td><div class="bold">${esc(h.name)}</div><div class="xs muted">${esc(h.countryPreset)}</div></td>
                  <td style="text-align:right;"><button class="btn btn-ghost btn-sm" data-del-hol="${h.id}">${icon('trash')}</button></td>
                </tr>
              `).join('') || `<tr><td colspan="3" class="empty-state">No holidays configured for ${year}.</td></tr>`}
            </tbody>
          </table>
        </div>
      </div>

      <div class="card">
        <div class="card-header">
          <h3>Blackout / Freeze Periods</h3>
          <button class="btn btn-primary btn-sm" id="btn-add-bo">${icon('plus')} Add Period</button>
        </div>
        <div class="table-wrap">
          <table>
            <thead><tr><th>Period</th><th>Scope</th><th>Mode</th><th></th></tr></thead>
            <tbody>
              ${blackouts.map(b => `
                <tr>
                  <td>
                    <div class="bold">${esc(b.name)}</div>
                    <div class="xs muted">${fmtDate(b.startDate)} – ${fmtDate(b.endDate)}</div>
                    <div class="xs secondary">${esc(b.reason)}</div>
                  </td>
                  <td class="small">${esc(b.departmentName)}</td>
                  <td>${b.blockSubmissions ? '<span class="badge badge-rejected">Blocked</span>' : '<span class="badge badge-pending">Warning</span>'}</td>
                  <td style="text-align:right;"><button class="btn btn-ghost btn-sm" data-del-bo="${b.id}">${icon('trash')}</button></td>
                </tr>
              `).join('') || `<tr><td colspan="4" class="empty-state">No blackout periods configured.</td></tr>`}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  `;

  panel.querySelector('#hol-prev').onclick = () => { ctx.holidayYear = year - 1; renderHolidaysTab(panel, ctx); };
  panel.querySelector('#hol-next').onclick = () => { ctx.holidayYear = year + 1; renderHolidaysTab(panel, ctx); };
  panel.querySelectorAll('[data-del-hol]').forEach(b => b.onclick = async () => {
    await api(`/api/admin/holidays/${b.dataset.delHol}`, { method: 'DELETE' });
    toast('Holiday removed.', 'success'); renderHolidaysTab(panel, ctx);
  });
  panel.querySelectorAll('[data-del-bo]').forEach(b => b.onclick = async () => {
    await api(`/api/admin/blackouts/${b.dataset.delBo}`, { method: 'DELETE' });
    toast('Blackout period removed.', 'success'); renderHolidaysTab(panel, ctx);
  });

  panel.querySelector('#btn-add-hol').onclick = () => {
    ctx.openModal({
      title: 'Add Public Holiday',
      body: `<form id="hol-form" class="flex-col gap-3">
        <div class="form-group"><label class="form-label">Name *</label><input class="input" name="name" required /></div>
        <div class="form-group"><label class="form-label">Date *</label><input class="input" type="date" name="date" required value="${year}-01-01" /></div>
        <div class="form-group"><label class="form-label">Description</label><input class="input" name="description" /></div>
      </form>`,
      footer: `<button class="btn btn-secondary" data-close>Cancel</button><button class="btn btn-primary" id="hol-save">Save</button>`
    });
    document.getElementById('hol-save').onclick = async () => {
      const f = new FormData(document.getElementById('hol-form'));
      try {
        await api('/api/admin/holidays', { method: 'POST', body: { name: f.get('name'), date: f.get('date'), isRecurringAnnually: false, countryPreset: 'CUSTOM', description: f.get('description') } });
        toast('Holiday added.', 'success'); ctx.closeModal(); renderHolidaysTab(panel, ctx);
      } catch (e) { toast(e.message, 'error'); }
    };
  };

  panel.querySelector('#btn-preset').onclick = () => {
    ctx.openModal({
      title: `Load Holiday Preset (${year})`,
      body: `<form id="preset-form" class="flex-col gap-3">
        <div class="form-group"><label class="form-label">Country Preset</label>
          <select class="select" name="presetCode">
            <option value="ZA">South Africa (12 holidays)</option>
            <option value="US">United States (9 federal holidays)</option>
            <option value="UK">United Kingdom (8 bank holidays)</option>
            <option value="INTL">Generic International (3 holidays)</option>
          </select>
        </div>
        <label class="flex items-center gap-2 small"><input type="checkbox" name="replace" /> Replace existing holidays for ${year}</label>
      </form>`,
      footer: `<button class="btn btn-secondary" data-close>Cancel</button><button class="btn btn-primary" id="preset-go">Load Holidays</button>`
    });
    document.getElementById('preset-go').onclick = async () => {
      const f = new FormData(document.getElementById('preset-form'));
      try {
        const res = await api('/api/admin/holidays/load-preset', { method: 'POST', body: { presetCode: f.get('presetCode'), year, replaceExistingForYear: f.get('replace') === 'on' } });
        toast(res.message, 'success'); ctx.closeModal(); renderHolidaysTab(panel, ctx);
      } catch (e) { toast(e.message, 'error'); }
    };
  };

  panel.querySelector('#btn-add-bo').onclick = () => {
    ctx.openModal({
      title: 'Add Blackout Period',
      body: `<form id="bo-form" class="flex-col gap-3">
        <div class="form-group"><label class="form-label">Title *</label><input class="input" name="name" required placeholder="e.g. Peak Retail Season" /></div>
        <div class="form-grid">
          <div class="form-group"><label class="form-label">Start Date *</label><input class="input" type="date" name="startDate" required /></div>
          <div class="form-group"><label class="form-label">End Date *</label><input class="input" type="date" name="endDate" required /></div>
        </div>
        <div class="form-group"><label class="form-label">Applies To</label>
          <select class="select" name="departmentId"><option value="">All Departments</option>${depts.map(d => `<option value="${d.id}">${esc(d.name)}</option>`).join('')}</select>
        </div>
        <div class="form-group"><label class="form-label">Reason</label><input class="input" name="reason" /></div>
        <label class="flex items-center gap-2 small"><input type="checkbox" name="blockSubmissions" /> Hard-block leave submissions (otherwise warn only)</label>
      </form>`,
      footer: `<button class="btn btn-secondary" data-close>Cancel</button><button class="btn btn-primary" id="bo-save">Save Period</button>`
    });
    document.getElementById('bo-save').onclick = async () => {
      const f = new FormData(document.getElementById('bo-form'));
      try {
        await api('/api/admin/blackouts', {
          method: 'POST',
          body: { name: f.get('name'), startDate: f.get('startDate'), endDate: f.get('endDate'), departmentId: f.get('departmentId') ? Number(f.get('departmentId')) : null, blockSubmissions: f.get('blockSubmissions') === 'on', reason: f.get('reason') || '' }
        });
        toast('Blackout period added.', 'success'); ctx.closeModal(); renderHolidaysTab(panel, ctx);
      } catch (e) { toast(e.message, 'error'); }
    };
  };
}

async function renderAuditTab(panel) {
  const logs = await api('/api/admin/audit-logs?limit=150');
  panel.innerHTML = `
    <div class="card">
      <div class="card-header flex-wrap">
        <div><h3>System Audit Log</h3><p class="small muted">Immutable compliance record of approvals, balance changes, and admin actions.</p></div>
        <a class="btn btn-secondary btn-sm" href="/api/admin/audit-logs/export.csv">${icon('download')} Export CSV</a>
      </div>
      <div class="table-wrap">
        <table>
          <thead><tr><th>Timestamp</th><th>Actor</th><th>Action</th><th>Reference</th><th>Details</th></tr></thead>
          <tbody>
            ${logs.map(l => `
              <tr>
                <td class="tabular small muted" style="white-space:nowrap;">${fmtDateTime(l.createdAt)}</td>
                <td class="bold small">${esc(l.actorName)}</td>
                <td><span class="badge badge-draft">${esc(l.action)}</span></td>
                <td class="small muted">${esc(l.entityId || l.entityType)}</td>
                <td class="small">${esc(l.details)}</td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>
    </div>
  `;
}

async function renderSettingsTab(panel, ctx) {
  const [s, depts, users] = await Promise.all([
    api('/api/admin/settings'),
    api('/api/departments'),
    api('/api/admin/users?includeInactive=false')
  ]);
  const workDays = (s.workingDaysCsv || '1,2,3,4,5').split(',').map(x => x.trim());
  const daysOfWeek = [
    { v: '1', l: 'Mon' }, { v: '2', l: 'Tue' }, { v: '3', l: 'Wed' }, { v: '4', l: 'Thu' }, { v: '5', l: 'Fri' }, { v: '6', l: 'Sat' }, { v: '0', l: 'Sun' }
  ];

  panel.innerHTML = `
    <div class="grid-2-1">
      <div class="card">
        <div class="card-header"><h3>Company Configuration</h3></div>
        <div class="card-body">
          <form id="settings-form" class="flex-col gap-4">
            <div class="form-grid">
              <div class="form-group"><label class="form-label">Company Name</label><input class="input" name="companyName" value="${esc(s.companyName)}" required /></div>
              <div class="form-group"><label class="form-label">Fiscal Year Start Month</label>
                <select class="select" name="fiscalYearStartMonth">
                  ${[1,2,3,4,5,6,7,8,9,10,11,12].map(m => `<option value="${m}" ${s.fiscalYearStartMonth === m ? 'selected' : ''}>${new Date(2026, m - 1, 1).toLocaleString(undefined, { month: 'long' })}</option>`).join('')}
                </select>
              </div>
            </div>
            <div class="form-group">
              <label class="form-label">Standard Working Days (excluded days are not deducted from leave)</label>
              <div class="flex gap-3 flex-wrap mt-1">
                ${daysOfWeek.map(d => `<label class="flex items-center gap-1 small bold"><input type="checkbox" name="wd" value="${d.v}" ${workDays.includes(d.v) ? 'checked' : ''} /> ${d.l}</label>`).join('')}
              </div>
            </div>
            <div class="form-grid">
              <div class="form-group"><label class="form-label">Default Dept (self-registration)</label>
                <select class="select" name="defaultDepartmentId"><option value="">None</option>${depts.map(d => `<option value="${d.id}" ${s.defaultDepartmentId === d.id ? 'selected' : ''}>${esc(d.name)}</option>`).join('')}</select>
              </div>
              <div class="form-group"><label class="form-label">Default Approver (self-registration)</label>
                <select class="select" name="defaultManagerId"><option value="">None</option>${users.filter(u => u.role !== 'Employee').map(u => `<option value="${u.id}" ${s.defaultManagerId === u.id ? 'selected' : ''}>${esc(u.fullName)}</option>`).join('')}</select>
              </div>
            </div>
            <label class="flex items-center gap-2 small bold"><input type="checkbox" name="allowSelfRegistration" ${s.allowSelfRegistration ? 'checked' : ''} /> Allow employees to self-register on sign-in page</label>
            <hr style="border:none;border-top:1px solid var(--border);margin:4px 0;" />
            <div>
              <h4 class="small bold mb-2">Optional Free Email SMTP (Gmail / Brevo / Resend)</h4>
              <div class="form-grid">
                <div class="form-group"><label class="form-label">SMTP Host</label><input class="input" name="smtpHost" value="${esc(s.smtpHost || '')}" placeholder="smtp.gmail.com" /></div>
                <div class="form-group"><label class="form-label">Port</label><input class="input" type="number" name="smtpPort" value="${s.smtpPort || 587}" /></div>
              </div>
              <div class="form-group mt-2"><label class="form-label">From Address</label><input class="input" name="smtpFromEmail" value="${esc(s.smtpFromEmail || '')}" placeholder="leave@yourcompany.com" /></div>
              <label class="flex items-center gap-2 small mt-2"><input type="checkbox" name="smtpEnabled" ${s.smtpEnabled ? 'checked' : ''} /> Enable outbound email notifications (configured via environment password)</label>
            </div>
            <div class="flex justify-end"><button class="btn btn-primary" type="submit">Save Settings</button></div>
          </form>
        </div>
      </div>

      <div class="flex-col gap-4">
        <div class="card">
          <div class="card-header"><h3>Zero-Cost Backup</h3></div>
          <div class="card-body flex-col gap-3">
            <p class="small secondary">LeaveFlow stores all data in a single portable SQLite database file — zero monthly database hosting fees! Download an instant snapshot anytime.</p>
            <a class="btn btn-primary" href="/api/admin/backup/download">${icon('database')} Download Database (.db)</a>
            <a class="btn btn-secondary" href="/api/reports/export/balances.csv">${icon('download')} Export Balances CSV</a>
            <a class="btn btn-secondary" href="/api/reports/export/requests.csv">${icon('download')} Export Requests CSV</a>
          </div>
        </div>
      </div>
    </div>
  `;

  panel.querySelector('#settings-form').onsubmit = async (e) => {
    e.preventDefault();
    const f = new FormData(e.target);
    const wd = [...e.target.querySelectorAll('input[name="wd"]:checked')].map(c => c.value).join(',');
    try {
      await api('/api/admin/settings', {
        method: 'PUT',
        body: {
          companyName: f.get('companyName'),
          countryPreset: s.countryPreset,
          workingDaysCsv: wd || '1,2,3,4,5',
          fiscalYearStartMonth: Number(f.get('fiscalYearStartMonth')),
          allowSelfRegistration: f.get('allowSelfRegistration') === 'on',
          defaultDepartmentId: f.get('defaultDepartmentId') ? Number(f.get('defaultDepartmentId')) : null,
          defaultManagerId: f.get('defaultManagerId') ? Number(f.get('defaultManagerId')) : null,
          maxPendingDaysWarning: s.maxPendingDaysWarning || 2,
          smtpHost: f.get('smtpHost') || null,
          smtpPort: Number(f.get('smtpPort') || 587),
          smtpFromEmail: f.get('smtpFromEmail') || null,
          smtpEnabled: f.get('smtpEnabled') === 'on'
        }
      });
      toast('Settings saved!', 'success');
      ctx.companyName = f.get('companyName');
      ctx.updateChrome();
    } catch (err) { toast(err.message, 'error'); }
  };
}
