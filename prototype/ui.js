const paths = {
  logo: '<rect x="3.5" y="3" width="7" height="5.5" rx="1.5"/><rect x="13.5" y="15.5" width="7" height="5.5" rx="1.5"/><path d="M7 8.5v7.5a2.5 2.5 0 0 0 2.5 2.5h4M10.5 5.75h4a2.5 2.5 0 0 1 2.5 2.5v3.25"/>',
  files: '<path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8Z"/><path d="M14 3v5h5M9 13h6M9 17h4"/>',
  users: '<path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="3.5"/><path d="M22 21v-2a4 4 0 0 0-3-3.85M16 3.5a3.5 3.5 0 0 1 0 7"/>',
  folder: '<path d="M3 7a2 2 0 0 1 2-2h4.2l1.8 2H19a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z"/>',
  folderPlus: '<path d="M3 7a2 2 0 0 1 2-2h4.2l1.8 2H19a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z"/><path d="M12 10.5v5M9.5 13h5"/>',
  trash: '<path d="M4 7h16M10 11v6M14 11v6M6 7l1 12a2 2 0 0 0 2 2h6a2 2 0 0 0 2-2l1-12M9 7V4a1 1 0 0 1 1-1h4a1 1 0 0 1 1 1v3"/>',
  settings: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09a1.65 1.65 0 0 0-1-1.51 1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09a1.65 1.65 0 0 0 1.51-1 1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33h.08a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82v.08a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1Z"/>',
  search: '<circle cx="11" cy="11" r="6.5"/><path d="m16 16 4.5 4.5"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  minus: '<path d="M5 12h14"/>',
  upload: '<path d="M12 15V4m-4 4 4-4 4 4M4 16v3a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-3"/>',
  download: '<path d="M12 4v11m-4-4 4 4 4-4M4 16v3a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-3"/>',
  chevron: '<path d="m9 6 6 6-6 6"/>',
  down: '<path d="m6 9 6 6 6-6"/>',
  left: '<path d="m15 6-6 6 6 6"/>',
  back: '<path d="M19 12H5m6-6-6 6 6 6"/>',
  more: '<circle cx="5" cy="12" r="1.25" fill="currentColor" stroke="none"/><circle cx="12" cy="12" r="1.25" fill="currentColor" stroke="none"/><circle cx="19" cy="12" r="1.25" fill="currentColor" stroke="none"/>',
  grid: '<rect x="3.5" y="3.5" width="6.5" height="6.5" rx="1.2"/><rect x="14" y="3.5" width="6.5" height="6.5" rx="1.2"/><rect x="3.5" y="14" width="6.5" height="6.5" rx="1.2"/><rect x="14" y="14" width="6.5" height="6.5" rx="1.2"/>',
  list: '<path d="M9 6h11M9 12h11M9 18h11M4 6h1M4 12h1M4 18h1"/>',
  sort: '<path d="M4 6h13M4 12h9M4 18h5m11-3-2.5 2.5L15 15m2.5 2.5V8"/>',
  lock: '<rect x="5" y="11" width="14" height="10" rx="2"/><path d="M8 11V7.5a4 4 0 0 1 8 0V11"/>',
  shield: '<path d="M12 21s7-3.2 7-9V5.5L12 3 5 5.5V12c0 5.8 7 9 7 9Z"/><path d="m9 12 2 2 4-4"/>',
  activity: '<path d="M3 12h4l2.5-7 5 14 2.5-7H21"/>',
  flow: '<rect x="8.5" y="3" width="7" height="5" rx="1.2"/><rect x="2.5" y="16" width="7" height="5" rx="1.2"/><rect x="14.5" y="16" width="7" height="5" rx="1.2"/><path d="M12 8v4m-6 4v-4h12v4"/>',
  close: '<path d="m6 6 12 12M18 6 6 18"/>',
  link: '<path d="M10 13.5a3.5 3.5 0 0 0 5 .5l2.5-2.5a3.5 3.5 0 0 0-5-5L11 8"/><path d="M14 10.5a3.5 3.5 0 0 0-5-.5L6.5 12.5a3.5 3.5 0 0 0 5 5L13 16"/>',
  logout: '<path d="M9 4H5a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h4m5-4 4-4-4-4m4 4H9"/>',
  switch: '<path d="M4 7h15m-3.5-3.5L19 7l-3.5 3.5M20 17H5m3.5-3.5L5 17l3.5 3.5"/>',
  edit: '<path d="M14.5 5.5 18.5 9.5M4 20l1.2-4.2L16.5 4.5a1.4 1.4 0 0 1 2 0l1 1a1.4 1.4 0 0 1 0 2L8.2 18.8Z"/>',
  copy: '<rect x="9" y="9" width="11" height="11" rx="2"/><path d="M15 9V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v7a2 2 0 0 0 2 2h3"/>',
  restore: '<path d="M3 10a8 8 0 1 1 2.2 5.6M3 5v5h5m4-3v5l3.2 2"/>',
  check: '<path d="m5 12.5 4.5 4.5L19 7.5"/>',
  arrow: '<path d="M5 12h14m-5-5 5 5-5 5"/>',
  eye: '<path d="M2.5 12s3.5-6 9.5-6 9.5 6 9.5 6-3.5 6-9.5 6-9.5-6-9.5-6Z"/><circle cx="12" cy="12" r="2.6"/>',
  clock: '<circle cx="12" cy="12" r="8.5"/><path d="M12 7.5V12l3 2"/>',
  save: '<path d="M5 4h11l3 3v12a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V4Z"/><path d="M8 4v5h7V4M8 20v-6h8v6"/>',
  canvasGrid: '<rect x="3.5" y="3.5" width="17" height="17" rx="2"/><path d="M3.5 9.5h17M3.5 15h17M9.5 3.5v17M15 3.5v17"/>',
  external: '<path d="M14 5h5v5M19 5l-8.5 8.5M18 13v5a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5"/>',
  info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 8h.01"/>',
  warn: '<path d="M10.3 4.2 2.4 18a1.8 1.8 0 0 0 1.55 2.7h16.1a1.8 1.8 0 0 0 1.55-2.7L13.7 4.2a1.9 1.9 0 0 0-3.4 0Z"/><path d="M12 9.5v4.5M12 17h.01"/>',
  connect: '<circle cx="5.5" cy="12" r="2.5"/><circle cx="18.5" cy="12" r="2.5"/><path d="M8 12h8"/>',
  database: '<ellipse cx="12" cy="6" rx="7.5" ry="3"/><path d="M4.5 6v12c0 1.66 3.36 3 7.5 3s7.5-1.34 7.5-3V6M4.5 12c0 1.66 3.36 3 7.5 3s7.5-1.34 7.5-3"/>',
};

export function icon(name, size = 16) {
  return `<svg class="ico" xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${paths[name] || ""}</svg>`;
}

const entities = { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" };
export const escapeHtml = (value) =>
  String(value ?? "").replace(/[&<>"']/g, (character) => entities[character]);

const stampFormatter = new Intl.DateTimeFormat("sv-SE", {
  timeZone: "Asia/Shanghai",
  year: "numeric",
  month: "2-digit",
  day: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
});

const compactDateFormatter = new Intl.DateTimeFormat("zh-CN", {
  timeZone: "Asia/Shanghai",
  month: "2-digit",
  day: "2-digit",
});

export const timestamp = (value) => (value ? stampFormatter.format(new Date(value)) : "—");
export const shortDate = (value) => (value ? compactDateFormatter.format(new Date(value)) : "—");

export function formatBytes(value) {
  if (value == null) return "—";
  if (value < 1024) return `${value} B`;
  if (value < 1024 * 1024) return `${(value / 1024).toFixed(1)} KB`;
  return `${(value / (1024 * 1024)).toFixed(2)} MB`;
}

export function openModal({ title, subtitle = "", body, submitLabel = "确认", cancelLabel = "取消", danger = false, wide = false, hideFooter = false, onSubmit }) {
  const previousFocus = document.activeElement;
  const node = document.createElement("dialog");
  node.className = `modal${wide ? " modal--wide" : ""}`;
  const titleId = `modal-title-${Math.random().toString(36).slice(2, 9)}`;
  node.setAttribute("aria-labelledby", titleId);
  node.innerHTML = `<form class="modal-form" novalidate>
    <header class="modal-head">
      <div class="modal-head-text">
        <h2 id="${titleId}">${escapeHtml(title)}</h2>
        ${subtitle ? `<p>${escapeHtml(subtitle)}</p>` : ""}
      </div>
      <button type="button" class="btn-icon btn-ghost btn-sm" data-modal-close aria-label="关闭">${icon("close", 16)}</button>
    </header>
    <div class="modal-body">
      ${body}
      <p class="form-error" role="alert" hidden></p>
    </div>
    ${
      hideFooter
        ? ""
        : `<footer class="modal-foot">
            <button type="button" class="btn btn-secondary" data-modal-close>${escapeHtml(cancelLabel)}</button>
            <button type="submit" class="btn ${danger ? "btn-danger" : "btn-primary"}">${escapeHtml(submitLabel)}</button>
          </footer>`
    }
  </form>`;

  const form = node.querySelector("form");
  const errorBox = form.querySelector(".form-error");
  const onHashChange = () => node.close();
  window.addEventListener("hashchange", onHashChange);

  node.addEventListener("click", (event) => {
    if (event.target === node || event.target.closest("[data-modal-close]")) node.close();
  });
  node.addEventListener(
    "close",
    () => {
      window.removeEventListener("hashchange", onHashChange);
      node.remove();
      if (previousFocus?.isConnected) previousFocus.focus();
    },
    { once: true },
  );

  form.addEventListener("input", () => {
    errorBox.hidden = true;
    errorBox.textContent = "";
    form.querySelectorAll("[aria-invalid='true']").forEach((el) => el.removeAttribute("aria-invalid"));
  });

  if (onSubmit) {
    form.addEventListener("submit", async (event) => {
      event.preventDefault();
      const submitBtn = form.querySelector('button[type="submit"]');
      if (submitBtn?.disabled) return;
      if (submitBtn) submitBtn.disabled = true;
      errorBox.hidden = true;
      try {
        await onSubmit(new FormData(form), node, form);
        if (node.open) node.close();
      } catch (err) {
        errorBox.textContent = err.message || "操作未能完成，请检查输入后重试。";
        errorBox.hidden = false;
      } finally {
        if (submitBtn) submitBtn.disabled = false;
      }
    });
  }

  document.body.append(node);
  node.showModal();
  const focusable = node.querySelector("[autofocus]");
  focusable?.focus();
  return node;
}
