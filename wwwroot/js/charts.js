import { esc, fmtDays } from './api.js';

export function renderBarChart(data, { height = 210, color = '#2563eb' } = {}) {
  if (!data || data.length === 0) return `<div class="empty-state">No data for this period.</div>`;
  const maxVal = Math.max(1, ...data.map(d => Number(d.days || 0)));
  const w = 640, h = height;
  const padL = 36, padR = 14, padT = 18, padB = 30;
  const innerW = w - padL - padR;
  const innerH = h - padT - padB;
  const slot = innerW / data.length;
  const barW = Math.min(34, slot * 0.6);

  const gridLines = [0, 0.25, 0.5, 0.75, 1].map(f => {
    const y = padT + innerH * (1 - f);
    const val = Math.round(maxVal * f);
    return `
      <line x1="${padL}" y1="${y}" x2="${w - padR}" y2="${y}" stroke="var(--border)" stroke-dasharray="${f === 0 ? '' : '3 3'}" />
      <text x="${padL - 8}" y="${y + 4}" text-anchor="end" font-size="10.5" fill="var(--text-muted)">${val}</text>
    `;
  }).join('');

  const bars = data.map((d, i) => {
    const val = Number(d.days || 0);
    const bh = (val / maxVal) * innerH;
    const x = padL + i * slot + (slot - barW) / 2;
    const y = padT + innerH - bh;
    return `
      <g>
        <title>${esc(d.month)}: ${fmtDays(val)} day(s)</title>
        <rect x="${x}" y="${y}" width="${barW}" height="${Math.max(val > 0 ? 3 : 0, bh)}" rx="5" fill="${color}" opacity="0.92" />
        ${val > 0 ? `<text x="${x + barW / 2}" y="${y - 5}" text-anchor="middle" font-size="10" font-weight="600" fill="var(--text-secondary)">${fmtDays(val)}</text>` : ''}
        <text x="${x + barW / 2}" y="${h - 10}" text-anchor="middle" font-size="11" fill="var(--text-muted)">${esc(d.month)}</text>
      </g>
    `;
  }).join('');

  return `<svg viewBox="0 0 ${w} ${h}" style="width:100%;height:auto;display:block;">${gridLines}${bars}</svg>`;
}

export function renderDonutChart(items) {
  if (!items || items.length === 0) return `<div class="empty-state">No approved leave recorded yet.</div>`;
  const total = items.reduce((s, x) => s + Number(x.days || 0), 0) || 1;
  const r = 64, cx = 86, cy = 86, circ = 2 * Math.PI * r;
  let offset = 0;

  const slices = items.map(item => {
    const val = Number(item.days || 0);
    const len = (val / total) * circ;
    const el = `<circle cx="${cx}" cy="${cy}" r="${r}" fill="none" stroke="${esc(item.color)}" stroke-width="22"
      stroke-dasharray="${len} ${circ - len}" stroke-dashoffset="${-offset}" transform="rotate(-90 ${cx} ${cy})">
      <title>${esc(item.name)}: ${fmtDays(val)} days</title>
    </circle>`;
    offset += len;
    return el;
  }).join('');

  const legend = items.map(item => {
    const pct = Math.round((Number(item.days || 0) / total) * 100);
    return `
      <div class="flex items-center justify-between gap-2" style="padding:5px 0;">
        <span class="type-pill"><span class="type-dot" style="background:${esc(item.color)}"></span>${esc(item.name)}</span>
        <span class="tabular bold small">${fmtDays(item.days)}d <span class="muted">(${pct}%)</span></span>
      </div>
    `;
  }).join('');

  return `
    <div class="flex items-center gap-5 flex-wrap">
      <svg viewBox="0 0 172 172" style="width:168px;height:168px;flex-shrink:0;">
        <circle cx="${cx}" cy="${cy}" r="${r}" fill="none" stroke="var(--surface-2)" stroke-width="22" />
        ${slices}
        <text x="${cx}" y="${cy - 2}" text-anchor="middle" font-size="22" font-weight="800" fill="var(--text)">${fmtDays(total)}</text>
        <text x="${cx}" y="${cy + 16}" text-anchor="middle" font-size="11" fill="var(--text-muted)">total days</text>
      </svg>
      <div style="flex:1;min-width:170px;">${legend}</div>
    </div>
  `;
}

export function renderHorizontalBars(items) {
  if (!items || items.length === 0) return `<div class="empty-state">No department data yet.</div>`;
  const maxVal = Math.max(1, ...items.map(i => Number(i.totalDays || 0)));
  return items.map(item => {
    const pct = (Number(item.totalDays || 0) / maxVal) * 100;
    return `
      <div style="margin-bottom:14px;">
        <div class="flex items-center justify-between mb-2">
          <span class="bold small">${esc(item.department)} <span class="muted">(${item.headcount} staff)</span></span>
          <span class="tabular small bold">${fmtDays(item.totalDays)}d <span class="muted">· avg ${item.avgDaysPerEmployee}d</span></span>
        </div>
        <div class="progress-track" style="height:9px;">
          <div class="progress-fill" style="width:${pct}%;background:var(--primary);border-radius:99px;"></div>
        </div>
      </div>
    `;
  }).join('');
}
