// Builds summary.html and summary.csv from the finished rows.
// The app reads <h1>, <p> and .wrap from summary.html to list several summaries together.

import fs from 'node:fs';

const CSS = fs.readFileSync(new URL('./report.css', import.meta.url), 'utf8');
const ICON = fs.readFileSync(new URL('./icon.svg', import.meta.url)).toString('base64');
const link = (file) => file.split('/').map(encodeURIComponent).join('/');

const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
const seconds = (ms) => (ms == null ? '' : (ms / 1000).toFixed(1) + ' s');
const millis = (ms) => (ms == null ? '' : Math.round(ms) + ' ms');
const cls = (v) => (v == null ? '' : v.toFixed(3));
const STATUS = {done: 'Done', locked: 'Needs sign-in', error: 'Failed'};

const SCORES = [
  ['performance', 'Performance'],
  ['accessibility', 'Accessibility'],
  ['bestPractices', 'Best Practices'],
  ['seo', 'SEO'],
];
const METRICS = [
  ['fcp', 'FCP', seconds],
  ['lcp', 'LCP', seconds],
  ['tbt', 'TBT', millis],
  ['cls', 'CLS', cls],
  ['speedIndex', 'Speed Index', seconds],
];

const level = (s) => (s == null ? '' : s >= 90 ? 'good' : s >= 50 ? 'ok' : 'bad');

export function buildSummaryHtml(info, rows) {
  const body = rows.map((r) => `<tr>
<td class="page"><a href="${esc(r.url)}">${esc(r.url)}</a>${r.note ? `<small>${esc(r.note)}</small>` : ''}</td>
<td>${esc(r.device)}</td>
<td>${r.report ? `<a href="${esc(link(r.report))}">Full report</a>` : esc(STATUS[r.status])}</td>
${SCORES.map(([k]) => `<td class="num"><span class="score ${level(r[k])}">${r[k] ?? '–'}</span></td>`).join('')}
${METRICS.map(([k, , f]) => `<td class="num">${f(r[k])}</td>`).join('')}
</tr>`).join('\n');

  return `<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>${esc(info.name)} - PageSpeed results</title>
<link rel="icon" href="data:image/svg+xml;base64,${ICON}">
<style>
${CSS}</style></head><body>
<section>
<h1>${esc(info.name)}</h1>
<p>${esc(info.started.toLocaleString())} · Lighthouse ${esc(info.lighthouseVersion || '–')} · ${
  info.runs > 1 ? `median of ${info.runs} runs per page` : '1 run per page'}${
  info.stopped ? ' · stopped before the end' : ''}</p>
<div class="wrap"><table><thead><tr><th>Page</th><th>Device</th><th>Report</th>${
  SCORES.map(([, t]) => `<th class="num">${t}</th>`).join('')}${
  METRICS.map(([, t]) => `<th class="num">${t}</th>`).join('')}</tr></thead>
<tbody>
${body}
</tbody></table></div>
</section></body></html>
`;
}

export function buildSummaryCsv(rows) {
  const cell = (v) => {
    let s = String(v ?? '');
    if (/^[=+@-]/.test(s) && isNaN(s)) s = "'" + s; // Keep Excel from running it as a formula.
    return /[",\r\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
  };
  const head = ['URL', 'Device', 'Status', ...SCORES.map(([, t]) => t),
    'FCP (ms)', 'LCP (ms)', 'TBT (ms)', 'CLS', 'Speed Index (ms)', 'Report', 'Note'];
  const round = (v) => (v == null ? '' : Math.round(v));
  const lines = rows.map((r) => [r.url, r.device, STATUS[r.status], ...SCORES.map(([k]) => r[k]),
    round(r.fcp), round(r.lcp), round(r.tbt), cls(r.cls), round(r.speedIndex), r.report, r.note]);
  return [head, ...lines].map((l) => l.map(cell).join(',')).join('\r\n') + '\r\n';
}
