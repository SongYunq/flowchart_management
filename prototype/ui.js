const paths = {
  logo: '<rect x="3.2" y="2.7" width="7" height="5.4" rx="1.4"/><rect x="13.8" y="15.9" width="7" height="5.4" rx="1.4"/><path d="M6.7 8.3v7.8a2.5 2.5 0 0 0 2.5 2.5h4.4M10.4 5.4h4.4a2.5 2.5 0 0 1 2.5 2.5v3.3"/>',
  files: '<rect x="5" y="3" width="14" height="18" rx="2"/><path d="M8.5 8h7m-7 4h7m-7 4H13"/>',
  users: '<path d="M16 21v-2a4 4 0 0 0-4-4H7a4 4 0 0 0-4 4v2m19 0v-2a4 4 0 0 0-3-3.8M16 3.4a4 4 0 0 1 0 7.7"/><circle cx="9.5" cy="7" r="4"/>',
  folder: '<path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z"/>',
  folderPlus: '<path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2zm9 3v6m-3-3h6"/>',
  trash: '<path d="M4 7h16m-14 0 1 13h10l1-13M9 7V4h6v3m-5 3v7m4-7v7"/>',
  settings: '<circle cx="12" cy="12" r="3"/><path d="m10 2-.6 2.7-2 .9-2.4-1.4-2.8 2.8 1.4 2.4-.9 2L0 12l2.7.6.9 2-1.4 2.4L5 19.8l2.4-1.4 2 .9.6 2.7h4l.6-2.7 2-.9 2.4 1.4 2.8-2.8-1.4-2.4.9-2L24 12l-2.7-.6-.9-2 1.4-2.4L19 4.2l-2.4 1.4-2-.9L14 2Z" transform="translate(1 1) scale(.92)"/>',
  search: '<circle cx="10.8" cy="10.8" r="5.8"/><path d="m15.3 15.3 4 4"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  upload: '<path d="M12 16V4m-4 4 4-4 4 4M4 15v4a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-4"/>',
  chevron: '<path d="m9 6 6 6-6 6"/>',
  down: '<path d="m6 9 6 6 6-6"/>',
  left: '<path d="m15 6-6 6 6 6"/>',
  more: '<circle cx="5" cy="12" r="1"/><circle cx="12" cy="12" r="1"/><circle cx="19" cy="12" r="1"/>',
  grid: '<rect x="4" y="4" width="6" height="6" rx="1"/><rect x="14" y="4" width="6" height="6" rx="1"/><rect x="4" y="14" width="6" height="6" rx="1"/><rect x="14" y="14" width="6" height="6" rx="1"/>',
  list: '<path d="M9 6h11M9 12h11M9 18h11M4 6h1m-1 6h1m-1 6h1"/>',
  sort: '<path d="M5 5h14M5 10h10m-10 5h6m-6 5h2"/>',
  lock: '<rect x="6" y="10" width="12" height="10" rx="2"/><path d="M8.5 10V7a3.5 3.5 0 0 1 7 0v3m-3.5 4v2"/>',
  shield: '<path d="M12 22s7-3 7-9V5l-7-3-7 3v8c0 6 7 9 7 9z"/><path d="m9 12 2 2 4-4"/>',
  activity: '<path d="M3 12h4l3-7 4 14 3-7h4"/>',
  flow: '<rect x="9" y="3" width="6" height="5" rx="1"/><rect x="3" y="16" width="6" height="5" rx="1"/><rect x="15" y="16" width="6" height="5" rx="1"/><path d="M12 8v4m-6 4v-4h12v4"/>',
  close: '<path d="m6 6 12 12M18 6 6 18"/>',
  filter: '<path d="M4 7h7m4 0h5M4 17h3m4 0h9"/><circle cx="13" cy="7" r="2"/><circle cx="9" cy="17" r="2"/>',
  link: '<path d="m10 13 4-4m-6 6-1 1a3.5 3.5 0 1 1-5-5l4-4a3.5 3.5 0 0 1 5 0m2 2 1-1a3.5 3.5 0 1 1 5 5l-4 4a3.5 3.5 0 0 1-5 0" transform="translate(1 1)"/>',
  logout: '<path d="M10 4H6a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h4m4-4 4-4-4-4m-5 4h12"/>',
  switch: '<path d="M3 7h17m-4-4 4 4-4 4m5 6H4m4-4-4 4 4 4"/>',
  edit: '<path d="M13.5 6.5 17 10M5 16.5l-1 3.5 3.5-1L20 6.5 17.5 4Z"/>',
  copy: '<rect x="8" y="8" width="12" height="12" rx="2"/><path d="M16 5V4H6a2 2 0 0 0-2 2v10h1"/>',
  restore: '<path d="M4 10a8 8 0 1 1 1 8M4 5v5h5m3-3v5l3 2"/>',
  check: '<path d="m5 12 5 5 9-9"/>',
  arrow: '<path d="M4 12h16m-6-6 6 6-6 6"/>',
  eye: '<path d="M2 12s4-6 10-6 10 6 10 6-4 6-10 6-10-6-10-6Z"/><circle cx="12" cy="12" r="2.5"/>',
};

export function icon(name, size = 20) {
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${paths[name] || ""}</svg>`;
}

const entities = { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" };
export const escapeHtml = value => String(value ?? "").replace(/[&<>"']/g, character => entities[character]);
const dateFormatter = new Intl.DateTimeFormat("zh-CN", {
  timeZone: "Asia/Shanghai", month: "long", day: "numeric",
});
const stampFormatter = new Intl.DateTimeFormat("sv-SE", {
  timeZone: "Asia/Shanghai", dateStyle: "short", timeStyle: "short",
});
export const shortDate = value => value ? dateFormatter.format(new Date(value)) : "—";
export const timestamp = value => value ? stampFormatter.format(new Date(value)) : "—";
