import { api, toast, esc, fmtDate, fmtShortDate, fmtDateTime, fmtDays, statusBadge, avatarHtml, icon, todayIso } from './api.js';
import { renderBarChart, renderDonutChart, renderHorizontalBars } from './charts.js';

// === REQUEST LEAVE MODAL (with live working-day calculator, conflict warning & file upload) ===
export async function openRequestLeaveModal(ctx, initialStart = null) {
  const [types, balances, colleagues] = await Promise.all([
    api('/api/leave/types'),
    api('/api/leave/balances'),
    api('/api/leave/colleagues')
  ]);
  const start = initialStart || todayIso();

  ctx.openModal({
    title: 'Request Leave',
    body: `
      <form id="req-form" class="flex-col gap-3">
        <div class="form-group">
          <label class="form-label">Leave Type *</label>
          <select class="select" name="leaveTypeId" id="rf-type">
            ${types.map(t => {
              const b = balances.find(x => x.leaveTypeId === t.id);
              const balText = t.deductsFromBalance ? ` — ${fmtDays(b?.availableDays ?? 0)}d available` : ' — Unpaid / untracked';
              return `<option value="${t.id}" data-half="${t.allowsHalfDay}">${esc(t.name)}${balText}</option>`;
            }).join('')}
          </select>
        </div>

        <div class="form-grid">
          <div class="form-group">
            <label class="form-label">Start Date *</label>
            <input class="input" type="date" name="startDate" id="rf-start" value="${esc(start)}" required />
          </div>
          <div class="form-group">
            <label class="form-label">End Date *</label>
            <input class="input" type="date" name="endDate" id="rf-end" value="${esc(start)}" required />
          </div>
        </div>

        <div class="form-group" id="rf-half-wrap">
          <label class="form-label">Duration Mode</label>
          <select class="select" name="halfDayMode" id="rf-half">
            <option value="None">Full Day(s)</option>
            <option value="Morning">Morning Half-Day (0.5 day)</option>
            <option value="Afternoon">Afternoon Half-Day (0.5 day)</option>
          </select>
          <span class="form-hint">Half-day applies when Start and End date are the same day.</span>
        </div>

        <div id="rf-preview" class="preview-box">
          <span class="small muted">Calculating working days…</span>
        </div>

        <div class="form-group">
          <label class="form-label">Reason / Notes *</label>
          <textarea class="textarea" name="reason" id="rf-reason" required placeholder="Brief reason for your leave request"></textarea>
        </div>

        <div class="form-grid">
          <div class="form-group">
            <label class="form-label">Handover Colleague (optional)</label>
            <select class="select" name="handoverToUserId">
              <option value="">None selected</option>
              ${colleagues.map(c => `<option value="${c.id}">${esc(c.fullName)} (${esc(c.departmentName)})</option>`).join('')}
            </select>
          </div>
          <div class="form-group">
            <label class="form-label">Supporting Document (optional)</label>
            <input class="input" type="file" id="rf-file" accept=".pdf,.png,.jpg,.jpeg,.webp" style="padding:6px 10px;" />
            <span class="form-hint" id="rf-file-hint">PDF, PNG, JPG up to 5 MB</span>
          </div>
        </div>

        <div class="form-group">
          <label class="form-label">Handover Notes (optional)</label>
          <input class="input" name="handoverNotes" placeholder="Key tasks or clients to cover while you're away" />
        </div>
      </form>
    `,
    footer: `
      <button class="btn btn-secondary" data-close>Cancel</button>
      <button class="btn btn-secondary" id="rf-draft">Save as Draft</button>
      <button class="btn btn-primary" id="rf-submit">${icon('check')} Submit Request</button>
    `
  });

  const typeEl = document.getElementById('rf-type');
  const startEl = document.getElementById('rf-start');
  const endEl = document.getElementById('rf-end');
  const halfEl = document.getElementById('rf-half');
  const previewEl = document.getElementById('rf-preview');

  async function refreshPreview() {
    if (endEl.value < startEl.value) endEl.value = startEl.value;
    const isSingle = startEl.value === endEl.value;
    const allowsHalf = typeEl.selectedOptions[0]?.dataset.half === 'true';
    halfEl.disabled = !isSingle || !allowsHalf;
    if (!isSingle || !allowsHalf) halfEl.value = 'None';

    try {
      const p = await api(`/api/leave/preview?leaveTypeId=${typeEl.value}&startDate=${startEl.value}&endDate=${endEl.value}&halfDayMode=${halfEl.value}`);
      let warnings = '';
      if (p.insufficientBalance) warnings += `<div class="alert alert-danger mt-2">Insufficient balance (${fmtDays(p.availableDays)}d available, ${fmtDays(p.totalDays)}d needed).</div>`;
      if (p.ownOverlaps?.length) warnings += `<div class="alert alert-danger mt-2">Overlaps with your existing request ${esc(p.ownOverlaps[0].requestNumber)} (${esc(p.ownOverlaps[0].status)}).</div>`;
      if (p.blackouts?.length) warnings += p.blackouts.map(b => `<div class="alert ${b.blockSubmissions ? 'alert-danger' : 'alert-warning'} mt-2">${b.blockSubmissions ? 'Blocked period' : 'Freeze warning'}: <strong>${esc(b.name)}</strong> — ${esc(b.reason)}</div>`).join('');
      if (p.teamOverlaps?.length) warnings += `<div class="alert alert-warning mt-2">${p.teamOverlaps.length} teammate(s) also off: ${p.teamOverlaps.map(o => esc(o.employeeName)).join(', ')}.</div>`;
      if (p.attachmentRequired) {
        document.getElementById('rf-file-hint').innerHTML = `<strong style="color:var(--warning)">Policy requires attachment (leave &gt; ${p.attachmentAfterDays} days)</strong>`;
      } else {
        document.getElementById('rf-file-hint').textContent = 'PDF, PNG, JPG up to 5 MB';
      }

      previewEl.innerHTML = `
        <div class="preview-stat-row">
          <div class="preview-stat"><strong>${fmtDays(p.totalDays)}</strong><span>Working Day(s)</span></div>
          <div class="preview-stat"><strong>${p.holidaysSkipped}</strong><span>Holiday(s) Skipped</span></div>
          <div class="preview-stat"><strong style="color:${p.projectedRemaining < 0 ? 'var(--danger)' : 'var(--success)'}">${fmtDays(p.projectedRemaining)}</strong><span>Balance After</span></div>
        </div>
        ${warnings}
      `;
    } catch (e) {
      previewEl.innerHTML = `<span class="small" style="color:var(--danger)">${esc(e.message)}</span>`;
    }
  }

  typeEl.onchange = refreshPreview;
  startEl.onchange = refreshPreview;
  endEl.onchange = refreshPreview;
  halfEl.onchange = refreshPreview;
  refreshPreview();

  async function submitForm(saveAsDraft) {
    const f = new FormData(document.getElementById('req-form'));
    const reason = (f.get('reason') || '').trim();
    if (!saveAsDraft && !reason) return toast('Please enter a reason for your leave request.', 'warning');

    const payload = {
      leaveTypeId: Number(f.get('leaveTypeId')),
      startDate: f.get('startDate'),
      endDate: f.get('endDate'),
      halfDayMode: f.get('halfDayMode') || 'None',
      reason: reason || 'Draft leave plan',
      handoverToUserId: f.get('handoverToUserId') ? Number(f.get('handoverToUserId')) : null,
      handoverNotes: f.get('handoverNotes') || null,
      saveAsDraft
    };

    try {
      const created = await api('/api/leave/requests', { method: 'POST', body: payload });
      const file = document.getElementById('rf-file').files[0];
      if (file && created?.id) {
        const fd = new FormData();
        fd.append('file', file);
        await api(`/api/leave/requests/${created.id}/attachment`, { method: 'POST', body: fd });
      }
      toast(saveAsDraft ? 'Saved as draft.' : 'Leave request submitted for approval!', 'success');
      ctx.closeModal();
      await ctx.refreshBadges();
      ctx.reloadRoute();
    } catch (e) { toast(e.message, 'error'); }
  }

  document.getElementById('rf-draft').onclick = () => submitForm(true);
  document.getElementById('rf-submit').onclick = () => submitForm(false);
}

// === REQUEST DETAIL SLIDE-OVER DRAWER ===
export async function openRequestDetailDrawer(ctx, requestId) {
  ctx.openDrawer(`<div class="modal-body"><div class="empty-state"><div class="spinner"></div></div></div>`);
  try {
    const data = await api(`/api/leave/requests/${requestId}`);
    const r = data.request;
    const isOwner = r.userId === ctx.user.id;
    const canApprove = r.status === 'Pending' && (ctx.user.role === 'HRAdmin' || (ctx.user.role === 'Manager' && !isOwner));
    const canCancel = (isOwner || ctx.user.role === 'HRAdmin') && ['Draft', 'Pending', 'Approved'].includes(r.status);

    ctx.openDrawer(`
      <div class="modal-header">
        <div>
          <h3>${esc(r.requestNumber)}</h3>
          <span class="xs muted">Submitted ${fmtDateTime(r.createdAt)}</span>
        </div>
        <button class="icon-btn" data-close-drawer>${icon('x')}</button>
      </div>
      <div class="modal-body">
        <div class="flex items-center justify-between">
          <div class="flex items-center gap-2">
            ${avatarHtml(r.employeeName, r.avatarColor)}
            <div>
              <div class="bold">${esc(r.employeeName)}</div>
              <div class="xs muted">${esc(r.departmentName)} · ${esc(r.employeeCode)}</div>
            </div>
          </div>
          ${statusBadge(r.status)}
        </div>

        <div class="preview-box">
          <div class="flex items-center justify-between mb-2">
            <span class="type-pill bold"><span class="type-dot" style="background:${esc(r.leaveTypeColor)}"></span>${esc(r.leaveTypeName)}</span>
            <span class="badge badge-draft">${fmtDays(r.totalDays)} working day(s)</span>
          </div>
          <div class="bold">${fmtDate(r.startDate)} → ${fmtDate(r.endDate)} ${r.halfDayMode !== 'None' ? `<span class="small muted">(${esc(r.halfDayMode)})</span>` : ''}</div>
          ${r.currentAvailableBalance !== null && r.currentAvailableBalance !== undefined ? `<div class="xs muted mt-1">Current available balance: <strong>${fmtDays(r.currentAvailableBalance)} day(s)</strong></div>` : ''}
        </div>

        <div>
          <div class="form-label mb-2">Reason</div>
          <p class="secondary">${esc(r.reason)}</p>
        </div>

        ${r.handoverToName ? `
        <div class="alert alert-info">
          <div><strong>Handover:</strong> ${esc(r.handoverToName)}${r.handoverNotes ? `<div class="xs mt-1">${esc(r.handoverNotes)}</div>` : ''}</div>
        </div>` : ''}

        ${r.hasAttachment ? `
        <div class="flex items-center justify-between" style="padding:10px 12px;border:1px solid var(--border);border-radius:9px;">
          <span class="flex items-center gap-2 small bold">${icon('paperclip')} ${esc(r.attachmentFileName)}</span>
          <a class="btn btn-secondary btn-sm" href="/api/leave/requests/${r.id}/attachment">${icon('download')} Download</a>
        </div>` : ''}

        ${data.teamOverlaps?.length ? `
        <div class="alert alert-warning">
          <div><strong>Team overlap (${data.teamOverlaps.length}):</strong> ${data.teamOverlaps.map(o => `${esc(o.employeeName)} (${esc(o.status)})`).join(', ')}</div>
        </div>` : ''}

        ${r.managerComment ? `
        <div class="preview-box">
          <div class="xs muted bold">Decision by ${esc(r.approverName || 'Manager')} · ${fmtDateTime(r.reviewedAt)}</div>
          <p class="small mt-1">${esc(r.managerComment)}</p>
        </div>` : ''}

        <div>
          <div class="form-label mb-2">Day-by-Day Calculation</div>
          <div class="flex flex-wrap gap-1">
            ${data.breakdown.map(d => {
              const bg = d.status === 'holiday' ? 'var(--warning-soft)' : d.status === 'weekend' ? 'var(--surface-2)' : 'var(--primary-soft)';
              const fg = d.status === 'holiday' ? 'var(--warning)' : d.status === 'weekend' ? 'var(--text-muted)' : 'var(--primary-text)';
              return `<span title="${esc(d.holidayName || d.status)}" style="background:${bg};color:${fg};padding:4px 8px;border-radius:6px;font-size:11px;font-weight:600;">${fmtShortDate(d.date)} (${d.countedDays}d)</span>`;
            }).join('')}
          </div>
        </div>

        ${data.history?.length ? `
        <div>
          <div class="form-label mb-2">Activity History</div>
          <div class="audit-timeline">
            ${data.history.map(h => `
              <div class="audit-step">
                <span class="audit-dot"></span>
                <div>
                  <div><strong>${esc(h.actorName)}</strong> · <span class="xs muted">${fmtDateTime(h.createdAt)}</span></div>
                  <div class="xs secondary">${esc(h.action)} — ${esc(h.details)}</div>
                </div>
              </div>
            `).join('')}
          </div>
        </div>` : ''}

        ${canApprove ? `
        <div class="form-group mt-2">
          <label class="form-label">Manager Comment (required to reject)</label>
          <textarea class="textarea" id="dr-comment" placeholder="Optional note on approval, required reason if rejecting…"></textarea>
        </div>` : ''}
      </div>
      <div class="modal-footer" style="justify-content:space-between;flex-wrap:wrap;">
        <div class="flex gap-2">
          ${isOwner && r.status === 'Draft' ? `<button class="btn btn-primary btn-sm" id="dr-submit-draft">Submit Draft</button>` : ''}
          ${canCancel ? `<button class="btn btn-danger-soft btn-sm" id="dr-cancel">${r.status === 'Pending' ? 'Withdraw' : 'Cancel Leave'}</button>` : ''}
        </div>
        <div class="flex gap-2">
          ${canApprove ? `
            <button class="btn btn-danger-soft" id="dr-reject">Reject</button>
            <button class="btn btn-success" id="dr-approve">${icon('check')} Approve</button>
          ` : `<button class="btn btn-secondary" data-close-drawer>Close</button>`}
        </div>
      </div>
    `);

    const approveBtn = document.getElementById('dr-approve');
    if (approveBtn) approveBtn.onclick = async () => {
      try {
        await api(`/api/leave/requests/${r.id}/approve`, { method: 'POST', body: { comment: document.getElementById('dr-comment').value } });
        toast('Leave request approved!', 'success'); ctx.closeDrawer(); await ctx.refreshBadges(); ctx.reloadRoute();
      } catch (e) { toast(e.message, 'error'); }
    };
    const rejectBtn = document.getElementById('dr-reject');
    if (rejectBtn) rejectBtn.onclick = async () => {
      const c = document.getElementById('dr-comment').value.trim();
      if (!c) return toast('Please enter a reason to reject this request.', 'warning');
      try {
        await api(`/api/leave/requests/${r.id}/reject`, { method: 'POST', body: { comment: c } });
        toast('Leave request rejected.', 'info'); ctx.closeDrawer(); await ctx.refreshBadges(); ctx.reloadRoute();
      } catch (e) { toast(e.message, 'error'); }
    };
    const submitDraftBtn = document.getElementById('dr-submit-draft');
    if (submitDraftBtn) submitDraftBtn.onclick = async () => {
      try {
        await api(`/api/leave/requests/${r.id}/submit`, { method: 'POST' });
        toast('Draft submitted for approval!', 'success'); ctx.closeDrawer(); await ctx.refreshBadges(); ctx.reloadRoute();
      } catch (e) { toast(e.message, 'error'); }
    };
    const cancelBtn = document.getElementById('dr-cancel');
    if (cancelBtn) cancelBtn.onclick = async () => {
      const reason = prompt(r.status === 'Pending' ? 'Reason for withdrawing (optional):' : 'Reason for cancelling approved leave:');
      if (reason === null) return;
      try {
        await api(`/api/leave/requests/${r.id}/cancel`, { method: 'POST', body: { reason: reason || 'Cancelled by user' } });
        toast('Request updated and balance restored.', 'success'); ctx.closeDrawer(); await ctx.refreshBadges(); ctx.reloadRoute();
      } catch (e) { toast(e.message, 'error'); }
    };
  } catch (e) {
    ctx.openDrawer(`<div class="modal-body"><div class="alert alert-danger">${esc(e.message)}</div></div>`);
  }
}

// === APPROVALS QUEUE (Manager & HR Admin) ===
export async function renderApprovalsView(container, ctx) {
  const tab = ctx.approvalsTab || 'Pending';
  container.innerHTML = `
    <div class="flex items-center justify-between flex-wrap gap-3 mb-4">
      <div class="tabs" id="app-tabs">
        <button class="tab-btn ${tab === 'Pending' ? 'active' : ''}" data-tab="Pending">Pending Queue</button>
        <button class="tab-btn ${tab === 'Approved' ? 'active' : ''}" data-tab="Approved">Approved</button>
        <button class="tab-btn ${tab === 'Rejected' ? 'active' : ''}" data-tab="Rejected">Rejected</button>
        <button class="tab-btn ${tab === 'delegations' ? 'active' : ''}" data-tab="delegations">Delegation</button>
      </div>
      ${tab === 'Pending' ? `<button class="btn btn-success btn-sm hidden" id="btn-bulk-approve">${icon('check')} Approve Selected (<span id="bulk-count">0</span>)</button>` : ''}
    </div>
    <div id="app-panel"></div>
  `;

  container.querySelectorAll('#app-tabs .tab-btn').forEach(b => {
    b.onclick = () => { ctx.approvalsTab = b.dataset.tab; renderApprovalsView(container, ctx); };
  });

  const panel = container.querySelector('#app-panel');
  if (tab === 'delegations') return renderDelegationsPanel(panel, ctx);

  const scope = ctx.user.role === 'HRAdmin' ? 'all' : 'team';
  const requests = await api(`/api/leave/requests?scope=${scope}&status=${tab}`);

  panel.innerHTML = `
    <div class="card">
      <div class="card-header">
        <h3>${esc(tab)} Requests (${requests.length})</h3>
        <span class="xs muted">Click any row to inspect full day breakdown, attachments, and history</span>
      </div>
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              ${tab === 'Pending' ? '<th style="width:36px;"><input type="checkbox" id="chk-all" /></th>' : ''}
              <th>Employee</th><th>Leave Type</th><th>Dates</th><th>Days</th><th>Balance / Conflicts</th><th>Status</th><th>Actions</th>
            </tr>
          </thead>
          <tbody>
            ${requests.map(r => `
              <tr class="clickable-row" data-open="${r.id}">
                ${tab === 'Pending' ? `<td onclick="event.stopPropagation()"><input type="checkbox" class="row-chk" value="${r.id}" ${r.userId === ctx.user.id && ctx.user.role !== 'HRAdmin' ? 'disabled' : ''} /></td>` : ''}
                <td>
                  <div class="flex items-center gap-2">
                    ${avatarHtml(r.employeeName, r.avatarColor, 'avatar-sm')}
                    <div><div class="bold">${esc(r.employeeName)}</div><div class="xs muted">${esc(r.departmentName)}</div></div>
                  </div>
                </td>
                <td><span class="type-pill"><span class="type-dot" style="background:${esc(r.leaveTypeColor)}"></span>${esc(r.leaveTypeName)}</span></td>
                <td class="small tabular">${fmtDate(r.startDate)} – ${fmtDate(r.endDate)}${r.halfDayMode !== 'None' ? `<div class="xs muted">${esc(r.halfDayMode)}</div>` : ''}</td>
                <td class="tabular bold">${fmtDays(r.totalDays)}d</td>
                <td>
                  ${r.currentAvailableBalance !== null ? `<div class="xs muted">Bal: <strong>${fmtDays(r.currentAvailableBalance)}d</strong></div>` : ''}
                  ${r.teamOverlaps?.length ? `<span class="badge badge-pending mt-1" title="${esc(r.teamOverlaps.join(', '))}">${icon('alertTriangle', 'width:12px')} ${r.teamOverlaps.length} overlap</span>` : `<span class="xs muted">No conflict</span>`}
                </td>
                <td>${statusBadge(r.status)}</td>
                <td onclick="event.stopPropagation()" class="flex gap-1">
                  ${r.status === 'Pending' ? `
                    <button class="btn btn-success-soft btn-sm" data-quick-approve="${r.id}">${icon('check')} Approve</button>
                    <button class="btn btn-danger-soft btn-sm" data-quick-reject="${r.id}">Reject</button>
                  ` : `<button class="btn btn-ghost btn-sm" data-open="${r.id}">View</button>`}
                </td>
              </tr>
            `).join('') || `<tr><td colspan="8" class="empty-state">${icon('checkCircle')}<span>No ${tab.toLowerCase()} leave requests.</span></td></tr>`}
          </tbody>
        </table>
      </div>
    </div>
  `;

  panel.querySelectorAll('[data-open]').forEach(el => el.onclick = () => openRequestDetailDrawer(ctx, Number(el.dataset.open)));
  panel.querySelectorAll('[data-quick-approve]').forEach(b => b.onclick = async () => {
    try {
      await api(`/api/leave/requests/${b.dataset.quickApprove}/approve`, { method: 'POST', body: { comment: 'Approved' } });
      toast('Approved!', 'success'); await ctx.refreshBadges(); renderApprovalsView(container, ctx);
    } catch (e) { toast(e.message, 'error'); }
  });
  panel.querySelectorAll('[data-quick-reject]').forEach(b => b.onclick = async () => {
    const comment = prompt('Please provide a reason for rejecting this request:');
    if (!comment) return;
    try {
      await api(`/api/leave/requests/${b.dataset.quickReject}/reject`, { method: 'POST', body: { comment } });
      toast('Rejected.', 'info'); await ctx.refreshBadges(); renderApprovalsView(container, ctx);
    } catch (e) { toast(e.message, 'error'); }
  });

  if (tab === 'Pending') {
    const bulkBtn = document.getElementById('btn-bulk-approve');
    const countEl = document.getElementById('bulk-count');
    const updateBulk = () => {
      const checked = [...panel.querySelectorAll('.row-chk:checked')];
      countEl.textContent = checked.length;
      bulkBtn.classList.toggle('hidden', checked.length === 0);
    };
    const chkAll = panel.querySelector('#chk-all');
    if (chkAll) chkAll.onchange = () => { panel.querySelectorAll('.row-chk:not(:disabled)').forEach(c => c.checked = chkAll.checked); updateBulk(); };
    panel.querySelectorAll('.row-chk').forEach(c => c.onchange = updateBulk);
    bulkBtn.onclick = async () => {
      const ids = [...panel.querySelectorAll('.row-chk:checked')].map(c => Number(c.value));
      try {
        const res = await api('/api/leave/requests/bulk-approve', { method: 'POST', body: { requestIds: ids, comment: 'Bulk approved' } });
        toast(`Approved ${res.approvedCount} request(s)!`, 'success');
        await ctx.refreshBadges(); renderApprovalsView(container, ctx);
      } catch (e) { toast(e.message, 'error'); }
    };
  }
}

async function renderDelegationsPanel(panel, ctx) {
  const [list, colleagues] = await Promise.all([api('/api/leave/delegations'), api('/api/leave/colleagues')]);
  panel.innerHTML = `
    <div class="card">
      <div class="card-header">
        <div><h3>Approval Delegations</h3><p class="small muted">Going on leave yourself? Temporarily delegate approval authority to another colleague.</p></div>
        <button class="btn btn-primary btn-sm" id="btn-add-del">${icon('plus')} New Delegation</button>
      </div>
      <div class="table-wrap">
        <table>
          <thead><tr><th>Delegator</th><th>Delegate</th><th>Period</th><th>Reason</th><th>Status</th><th></th></tr></thead>
          <tbody>
            ${list.map(d => `
              <tr>
                <td class="bold">${esc(d.delegatorName)}</td>
                <td>${esc(d.delegateName)}</td>
                <td class="small tabular">${fmtDate(d.startDate)} – ${fmtDate(d.endDate)}</td>
                <td class="small muted">${esc(d.reason || '—')}</td>
                <td>${d.isActive ? '<span class="badge badge-approved">Active</span>' : '<span class="badge badge-draft">Revoked</span>'}</td>
                <td style="text-align:right;">${d.isActive ? `<button class="btn btn-danger-soft btn-sm" data-revoke="${d.id}">Revoke</button>` : ''}</td>
              </tr>
            `).join('') || `<tr><td colspan="6" class="empty-state">No active approval delegations.</td></tr>`}
          </tbody>
        </table>
      </div>
    </div>
  `;
  panel.querySelectorAll('[data-revoke]').forEach(b => b.onclick = async () => {
    await api(`/api/leave/delegations/${b.dataset.revoke}`, { method: 'DELETE' });
    toast('Delegation revoked.', 'success'); renderDelegationsPanel(panel, ctx);
  });
  panel.querySelector('#btn-add-del').onclick = () => {
    ctx.openModal({
      title: 'Delegate Approvals',
      body: `<form id="del-form" class="flex-col gap-3">
        <div class="form-group"><label class="form-label">Delegate To *</label>
          <select class="select" name="delegateId">${colleagues.map(c => `<option value="${c.id}">${esc(c.fullName)} (${esc(c.role)})</option>`).join('')}</select>
        </div>
        <div class="form-grid">
          <div class="form-group"><label class="form-label">Start Date</label><input class="input" type="date" name="startDate" value="${todayIso()}" required /></div>
          <div class="form-group"><label class="form-label">End Date</label><input class="input" type="date" name="endDate" value="${todayIso()}" required /></div>
        </div>
        <div class="form-group"><label class="form-label">Reason</label><input class="input" name="reason" placeholder="e.g. Out of office for annual leave" /></div>
      </form>`,
      footer: `<button class="btn btn-secondary" data-close>Cancel</button><button class="btn btn-primary" id="del-save">Activate Delegation</button>`
    });
    document.getElementById('del-save').onclick = async () => {
      const f = new FormData(document.getElementById('del-form'));
      try {
        await api('/api/leave/delegations', { method: 'POST', body: { delegateId: Number(f.get('delegateId')), startDate: f.get('startDate'), endDate: f.get('endDate'), reason: f.get('reason') } });
        toast('Delegation activated!', 'success'); ctx.closeModal(); renderDelegationsPanel(panel, ctx);
      } catch (e) { toast(e.message, 'error'); }
    };
  };
}

// === INTERACTIVE CALENDAR & TEAM TIMELINE ===
export async function renderCalendarView(container, ctx) {
  const now = new Date();
  const year = ctx.calYear || now.getFullYear();
  const month = ctx.calMonth || (now.getMonth() + 1);
  const mode = ctx.calMode || 'grid';
  const deptFilter = ctx.calDept || '';
  const myOnly = !!ctx.calMyOnly;

  const [depts, data] = await Promise.all([
    api('/api/departments'),
    api(`/api/calendar/events?year=${year}&month=${month}${deptFilter ? `&departmentId=${deptFilter}` : ''}&myOnly=${myOnly}`)
  ]);
  const monthLabel = new Date(year, month - 1, 1).toLocaleString(undefined, { month: 'long', year: 'numeric' });
  const today = todayIso();

  container.innerHTML = `
    <div class="card">
      <div class="card-header flex-wrap gap-3">
        <div class="flex items-center gap-2">
          <button class="btn btn-secondary btn-sm" id="cal-prev">${icon('chevronLeft')}</button>
          <h3 style="min-width:160px;text-align:center;">${esc(monthLabel)}</h3>
          <button class="btn btn-secondary btn-sm" id="cal-next">${icon('chevronRight')}</button>
          <button class="btn btn-ghost btn-sm" id="cal-today">Today</button>
        </div>
        <div class="flex items-center gap-2 flex-wrap">
          ${ctx.user.role !== 'Employee' ? `
            <select class="select input-inline" id="cal-dept" style="min-width:140px;">
              <option value="">All Departments</option>
              ${depts.map(d => `<option value="${d.id}" ${String(deptFilter) === String(d.id) ? 'selected' : ''}>${esc(d.name)}</option>`).join('')}
            </select>
          ` : ''}
          <label class="flex items-center gap-1 small bold" style="cursor:pointer;">
            <input type="checkbox" id="cal-myonly" ${myOnly ? 'checked' : ''} /> My Leave Only
          </label>
          <div class="tabs">
            <button class="tab-btn ${mode === 'grid' ? 'active' : ''}" id="mode-grid">Month</button>
            <button class="tab-btn ${mode === 'timeline' ? 'active' : ''}" id="mode-tl">Team Timeline</button>
          </div>
          <a class="btn btn-secondary btn-sm" href="/api/calendar/export.ics?myOnly=${myOnly}">${icon('download')} .ICS</a>
        </div>
      </div>
      <div id="cal-body"></div>
      <div style="padding:10px 18px;border-top:1px solid var(--border);" class="flex items-center gap-4 flex-wrap xs muted">
        <span><strong style="color:var(--success)">■</strong> Approved Leave</span>
        <span><strong style="color:var(--warning)">▤</strong> Pending Approval (striped)</span>
        <span><strong style="color:var(--warning)">●</strong> Public Holiday</span>
        <span>Click any date cell in Month view to request leave starting that day.</span>
      </div>
    </div>
  `;

  container.querySelector('#cal-prev').onclick = () => {
    let m = month - 1, y = year; if (m < 1) { m = 12; y--; }
    ctx.calYear = y; ctx.calMonth = m; renderCalendarView(container, ctx);
  };
  container.querySelector('#cal-next').onclick = () => {
    let m = month + 1, y = year; if (m > 12) { m = 1; y++; }
    ctx.calYear = y; ctx.calMonth = m; renderCalendarView(container, ctx);
  };
  container.querySelector('#cal-today').onclick = () => { ctx.calYear = now.getFullYear(); ctx.calMonth = now.getMonth() + 1; renderCalendarView(container, ctx); };
  container.querySelector('#mode-grid').onclick = () => { ctx.calMode = 'grid'; renderCalendarView(container, ctx); };
  container.querySelector('#mode-tl').onclick = () => { ctx.calMode = 'timeline'; renderCalendarView(container, ctx); };
  container.querySelector('#cal-myonly').onchange = (e) => { ctx.calMyOnly = e.target.checked; renderCalendarView(container, ctx); };
  const deptSel = container.querySelector('#cal-dept');
  if (deptSel) deptSel.onchange = (e) => { ctx.calDept = e.target.value; renderCalendarView(container, ctx); };

  const body = container.querySelector('#cal-body');
  const holidayMap = Object.fromEntries(data.holidays.map(h => [h.date, h.name]));

  if (mode === 'grid') {
    const first = new Date(year, month - 1, 1);
    const startOffset = (first.getDay() + 6) % 7; // Mon=0
    const daysInMonth = new Date(year, month, 0).getDate();
    const totalCells = Math.ceil((startOffset + daysInMonth) / 7) * 7;
    const headers = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
    let cells = headers.map(h => `<div class="cal-head-cell">${h}</div>`).join('');

    for (let i = 0; i < totalCells; i++) {
      const d = new Date(year, month - 1, 1 - startOffset + i);
      const iso = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
      const inMonth = d.getMonth() === month - 1;
      const isWeekend = d.getDay() === 0 || d.getDay() === 6;
      const hol = holidayMap[iso];
      const dayEvs = data.events.filter(ev => ev.startDate <= iso && ev.endDate >= iso);

      cells += `
        <div class="cal-cell ${inMonth ? '' : 'other-month'} ${isWeekend ? 'weekend' : ''} ${hol ? 'holiday' : ''} ${iso === today ? 'today' : ''}" data-date="${iso}">
          <div class="cal-day-num">${d.getDate()}</div>
          ${hol ? `<div class="cal-holiday-label" title="${esc(hol)}">★ ${esc(hol)}</div>` : ''}
          ${dayEvs.slice(0, 3).map(ev => `<div class="cal-pill ${ev.status === 'Pending' ? 'pending' : ''}" style="background-color:${esc(ev.color)}" data-ev="${ev.id}" title="${esc(ev.employeeName)} — ${esc(ev.leaveTypeName)} (${esc(ev.status)})">${esc(ev.employeeName.split(' ')[0])} · ${esc(ev.leaveTypeName.split(' ')[0])}</div>`).join('')}
          ${dayEvs.length > 3 ? `<div class="xs muted bold">+${dayEvs.length - 3} more</div>` : ''}
        </div>
      `;
    }
    body.innerHTML = `<div class="cal-grid">${cells}</div>`;
    body.querySelectorAll('.cal-cell').forEach(cell => {
      cell.onclick = (e) => {
        if (e.target.dataset.ev) {
          const ev = data.events.find(x => x.id == e.target.dataset.ev);
          if (ev && (ev.isOwn || ctx.user.role !== 'Employee')) openRequestDetailDrawer(ctx, ev.id);
          return;
        }
        openRequestLeaveModal(ctx, cell.dataset.date);
      };
    });
  } else {
    // Team Gantt Timeline
    const daysInMonth = new Date(year, month, 0).getDate();
    const days = Array.from({ length: daysInMonth }, (_, i) => {
      const d = new Date(year, month - 1, i + 1);
      const iso = `${year}-${String(month).padStart(2, '0')}-${String(i + 1).padStart(2, '0')}`;
      return { num: i + 1, dow: d.toLocaleDateString(undefined, { weekday: 'narrow' }), iso, isWeekend: d.getDay() === 0 || d.getDay() === 6, hol: holidayMap[iso] };
    });

    const headerCols = days.map(d => `<th class="timeline-day-col ${d.isWeekend ? 'weekend' : ''} ${d.hol ? 'holiday' : ''} ${d.iso === today ? 'today' : ''}" title="${esc(d.hol || d.iso)}"><div>${d.num}</div><div class="xs muted">${d.dow}</div></th>`).join('');
    const rows = data.employees.map(emp => {
      const empEvs = data.events.filter(e => e.userId === emp.id);
      const cells = days.map(d => {
        const match = empEvs.find(e => e.startDate <= d.iso && e.endDate >= d.iso);
        return `<td class="timeline-day-col ${d.isWeekend ? 'weekend' : ''} ${d.hol ? 'holiday' : ''}">
          ${match ? `<span class="tl-bar ${match.status === 'Pending' ? 'pending' : ''}" style="background-color:${esc(match.color)}" data-ev="${match.id}" title="${esc(emp.fullName)}: ${esc(match.leaveTypeName)} (${esc(match.status)})"></span>` : ''}
        </td>`;
      }).join('');
      return `<tr><td class="timeline-emp-col"><div class="flex items-center gap-2">${avatarHtml(emp.fullName, emp.avatarColor, 'avatar-sm')}<div style="min-width:0;"><div class="bold small truncate">${esc(emp.fullName)}</div><div class="xs muted truncate">${esc(emp.departmentName)}</div></div></div></td>${cells}</tr>`;
    }).join('');

    const footerCounts = days.map(d => {
      const count = data.events.filter(e => e.status === 'Approved' && e.startDate <= d.iso && e.endDate >= d.iso).length;
      return `<td class="tl-footer-count ${count >= 2 ? 'high' : ''}">${count > 0 ? count : ''}</td>`;
    }).join('');

    body.innerHTML = `<div class="timeline-wrap"><table class="timeline-table"><thead><tr><th class="timeline-emp-col">Employee</th>${headerCols}</tr></thead><tbody>${rows}</tbody><tfoot><tr><td class="timeline-emp-col small bold muted">Out of Office (Approved)</td>${footerCounts}</tr></tfoot></table></div>`;
    body.querySelectorAll('[data-ev]').forEach(el => {
      el.onclick = () => {
        const ev = data.events.find(x => x.id == el.dataset.ev);
        if (ev && (ev.isOwn || ctx.user.role !== 'Employee')) openRequestDetailDrawer(ctx, ev.id);
      };
    });
  }
}

// === REPORTS & ANALYTICS ===
export async function renderReportsView(container, ctx) {
  const year = ctx.reportYear || new Date().getFullYear();
  const data = await api(`/api/reports/analytics?year=${year}`);

  container.innerHTML = `
    <div class="flex items-center justify-between flex-wrap gap-3 mb-4">
      <div class="flex items-center gap-2">
        <button class="btn btn-secondary btn-sm" id="rep-prev">${icon('chevronLeft')}</button>
        <h3>Leave Analytics — ${year}</h3>
        <button class="btn btn-secondary btn-sm" id="rep-next">${icon('chevronRight')}</button>
      </div>
      <div class="flex gap-2 flex-wrap">
        <a class="btn btn-secondary btn-sm" href="/api/reports/export/requests.csv?year=${year}">${icon('download')} Requests CSV</a>
        <a class="btn btn-secondary btn-sm" href="/api/reports/export/balances.csv?year=${year}">${icon('download')} Balances CSV</a>
        <button class="btn btn-primary btn-sm" onclick="window.print()">${icon('printer')} Print / Save PDF</button>
      </div>
    </div>

    <div class="grid-4 mb-4">
      <div class="kpi-card"><div><div class="kpi-label">Approved Leave Days</div><div class="kpi-value">${fmtDays(data.summary.totalApprovedDays)}</div><div class="kpi-sub">${data.summary.totalApprovedRequests} approved requests</div></div><div class="kpi-icon" style="background:var(--success-soft);color:var(--success);">${icon('checkCircle')}</div></div>
      <div class="kpi-card"><div><div class="kpi-label">Pending Queue</div><div class="kpi-value">${data.summary.totalPending}</div><div class="kpi-sub">awaiting decision</div></div><div class="kpi-icon" style="background:var(--warning-soft);color:var(--warning);">${icon('clock')}</div></div>
      <div class="kpi-card"><div><div class="kpi-label">Rejected Requests</div><div class="kpi-value">${data.summary.totalRejected}</div><div class="kpi-sub">in ${year}</div></div><div class="kpi-icon" style="background:var(--danger-soft);color:var(--danger);">${icon('alertTriangle')}</div></div>
      <div class="kpi-card"><div><div class="kpi-label">Unused Annual Liability</div><div class="kpi-value">${fmtDays(data.summary.totalUnusedAnnualDays)}</div><div class="kpi-sub">days remaining org-wide</div></div><div class="kpi-icon" style="background:var(--primary-soft);color:var(--primary);">${icon('barChart')}</div></div>
    </div>

    <div class="grid-2-1 mb-4">
      <div class="card">
        <div class="card-header"><h3>Monthly Leave Trend (${year})</h3></div>
        <div class="card-body">${renderBarChart(data.monthlyTrend)}</div>
      </div>
      <div class="card">
        <div class="card-header"><h3>Breakdown by Leave Type</h3></div>
        <div class="card-body">${renderDonutChart(data.byType)}</div>
      </div>
    </div>

    <div class="grid-1-1">
      <div class="card">
        <div class="card-header"><h3>Leave Days by Department</h3></div>
        <div class="card-body">${renderHorizontalBars(data.byDepartment)}</div>
      </div>
      <div class="card">
        <div class="card-header"><h3>Annual Leave Balance Liability</h3></div>
        <div class="table-wrap" style="max-height:340px;">
          <table>
            <thead><tr><th>Employee</th><th>Dept</th><th>Used</th><th>Available</th><th>Utilization</th></tr></thead>
            <tbody>
              ${data.liability.map(l => `
                <tr>
                  <td><div class="bold small">${esc(l.fullName)}</div><div class="xs muted">${esc(l.employeeCode)}</div></td>
                  <td class="small">${esc(l.department)}</td>
                  <td class="tabular small">${fmtDays(l.used)} / ${fmtDays(l.entitled)}</td>
                  <td class="tabular bold" style="color:${l.available >= 15 ? 'var(--warning)' : 'var(--text)'}">${fmtDays(l.available)}d</td>
                  <td class="tabular small">${l.utilizationPercent}%</td>
                </tr>
              `).join('')}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  `;

  container.querySelector('#rep-prev').onclick = () => { ctx.reportYear = year - 1; renderReportsView(container, ctx); };
  container.querySelector('#rep-next').onclick = () => { ctx.reportYear = year + 1; renderReportsView(container, ctx); };
}
