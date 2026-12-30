// Builds summary.html and summary.csv from the finished rows.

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
<td>${r.report ? `<a href="${esc(r.report)}">Full report</a>` : esc(STATUS[r.status])}</td>
${SCORES.map(([k]) => `<td class="num"><span class="score ${level(r[k])}">${r[k] ?? '–'}</span></td>`).join('')}
${METRICS.map(([k, , f]) => `<td class="num">${f(r[k])}</td>`).join('')}
</tr>`).join('\n');

  return `<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>${esc(info.name)} - PageSpeed results</title>
<style>
body{font:15px/1.45 "Segoe UI",sans-serif;margin:32px;color:#1f2328;background:#fff}
h1{margin:0 0 4px;font-size:26px} p{margin:0 0 20px;color:#57606a}
.wrap{overflow-x:auto} table{border-collapse:collapse;width:100%}
th,td{padding:10px 12px;border-bottom:1px solid #d8dee4;text-align:left;white-space:nowrap}
th{font-size:13px;color:#57606a} .num{text-align:right;font-variant-numeric:tabular-nums}
.page{white-space:normal;min-width:260px;word-break:break-word} small{display:block;color:#57606a}
a{color:#0a58ca} .score{display:inline-block;min-width:34px;padding:2px 6px;border-radius:12px;text-align:center;font-weight:600}
.good{background:#d8f5e3;color:#0b6b34}.ok{background:#fff0d1;color:#8a4b00}.bad{background:#fddcda;color:#a8201a}
</style></head><body>
<h1>${esc(info.name)}</h1>
<p>${esc(info.started.toLocaleString())} · Lighthouse ${esc(info.lighthouseVersion || '–')} · ${
  info.runs > 1 ? `median of ${info.runs} runs per page` : '1 run per page'}${
  info.stopped ? ' · stopped before the end' : ''}</p>
<div class="wrap"><table><thead><tr><th>Page</th><th>Device</th><th>Report</th>${
  SCORES.map(([, t]) => `<th class="num">${t}</th>`).join('')}${
  METRICS.map(([, t]) => `<th class="num">${t}</th>`).join('')}</tr></thead>
<tbody>
${body}
</tbody></table></div></body></html>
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
