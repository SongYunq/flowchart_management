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
  eyeOff: '<path d="M9.88 6.24A9.8 9.8 0 0 1 12 6c6 0 9.5 6 9.5 6a16.5 16.5 0 0 1-3.35 3.85"/><path d="M6.4 7.7C4.05 9.2 2.5 12 2.5 12s3.5 6 9.5 6c1.55 0 2.96-.35 4.2-.95"/><path d="M10.16 10.16a2.6 2.6 0 0 0 3.68 3.68"/><path d="M3 3l18 18"/>',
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

export function passwordInput({
  name,
  value = "",
  placeholder = "",
  autocomplete = "current-password",
  required = true,
  minlength = null,
  maxlength = null,
  autofocus = false,
}) {
  const attrs = [
    'class="input"',
    'type="password"',
    `name="${escapeHtml(name)}"`,
    value ? `value="${escapeHtml(value)}"` : "",
    placeholder ? `placeholder="${escapeHtml(placeholder)}"` : "",
    autocomplete ? `autocomplete="${escapeHtml(autocomplete)}"` : "",
    required ? "required" : "",
    minlength != null ? `minlength="${minlength}"` : "",
    maxlength != null ? `maxlength="${maxlength}"` : "",
    autofocus ? "autofocus" : "",
  ]
    .filter(Boolean)
    .join(" ");

  return `<span class="password-wrap">
    <input ${attrs}>
    <button type="button" class="password-toggle" data-password-toggle aria-label="显示密码" aria-pressed="false" title="显示密码">
      ${icon("eye", 16)}
    </button>
  </span>`;
}

let passwordToggleBound = false;
function ensurePasswordToggleHandler() {
  if (passwordToggleBound || typeof document === "undefined") return;
  passwordToggleBound = true;
  document.addEventListener("click", (event) => {
    const toggle = event.target.closest("[data-password-toggle]");
    if (!toggle) return;
    event.preventDefault();
    const wrap = toggle.closest(".password-wrap");
    const input = wrap?.querySelector("input");
    if (!input) return;

    const reveal = input.type === "password";
    const selStart = input.selectionStart;
    const selEnd = input.selectionEnd;
    input.type = reveal ? "text" : "password";
    toggle.setAttribute("aria-pressed", String(reveal));
    toggle.setAttribute("aria-label", reveal ? "隐藏密码" : "显示密码");
    toggle.setAttribute("title", reveal ? "隐藏密码" : "显示密码");
    toggle.innerHTML = icon(reveal ? "eyeOff" : "eye", 16);
    input.focus({ preventScroll: true });
    if (typeof selStart === "number" && typeof selEnd === "number") {
      try {
        input.setSelectionRange(selStart, selEnd);
      } catch {
        // ignore selection restoration errors
      }
    }
  });
}
ensurePasswordToggleHandler();

let activeSelectEntry = null;

function closeActiveSelect(restoreFocus = false) {
  if (!activeSelectEntry) return;
  const entry = activeSelectEntry;
  activeSelectEntry = null;
  entry.listbox.hidden = true;
  entry.listbox.style.left = "";
  entry.listbox.style.top = "";
  entry.listbox.style.minWidth = "";
  entry.shell.classList.remove("is-open");
  entry.trigger.setAttribute("aria-expanded", "false");
  if (restoreFocus && entry.trigger.isConnected) {
    entry.trigger.focus({ preventScroll: true });
  }
}

function positionSelectListbox(entry) {
  const { trigger, listbox, isPill, isSm } = entry;
  const rect = trigger.getBoundingClientRect();
  const margin = 12;
  const minW = Math.max(rect.width, isPill || isSm ? 144 : rect.width);

  listbox.style.minWidth = `${Math.round(minW)}px`;
  listbox.style.left = "0px";
  listbox.style.top = "0px";
  listbox.hidden = false;

  const popRect = listbox.getBoundingClientRect();
  const effectiveW = Math.max(minW, popRect.width);
  const left = Math.max(
    margin,
    Math.min(
      window.innerWidth - effectiveW - margin,
      isPill || isSm ? rect.right - effectiveW : rect.left,
    ),
  );
  const spaceBelow = window.innerHeight - rect.bottom - margin;
  const spaceAbove = rect.top - margin;
  const placeBelow = spaceBelow >= popRect.height + 6 || spaceBelow >= spaceAbove;
  const top = placeBelow
    ? Math.min(window.innerHeight - popRect.height - margin, rect.bottom + 6)
    : Math.max(margin, rect.top - popRect.height - 6);

  listbox.style.left = `${Math.round(left)}px`;
  listbox.style.top = `${Math.round(Math.max(margin, top))}px`;
}

function syncEnhancedSelect(select) {
  const entry = select._agSelect;
  if (!entry) return;
  const selectedOpt = select.options[select.selectedIndex] ?? select.options[0];
  entry.label.textContent = selectedOpt ? selectedOpt.textContent.trim() : "";
  const isPlaceholder = Boolean(select.required && select.value === "");
  entry.label.classList.toggle("is-placeholder", isPlaceholder);
  entry.trigger.disabled = select.disabled;
  if (select.getAttribute("aria-invalid") === "true") {
    entry.trigger.setAttribute("aria-invalid", "true");
  } else {
    entry.trigger.removeAttribute("aria-invalid");
  }
}

function enhanceSelect(select) {
  if (!(select instanceof HTMLSelectElement) || select._agSelect) return;
  if (!select.matches(".select, .select-pill > select")) return;

  const isPill = Boolean(select.closest(".select-pill"));
  const isSm = select.classList.contains("select--sm");

  const shell = document.createElement("span");
  shell.className = `select-shell${isPill ? " select-shell--pill" : ""}${isSm ? " select-shell--sm" : ""}`;

  const trigger = document.createElement("button");
  trigger.type = "button";
  trigger.className = `select-trigger${isPill ? " select-trigger--pill" : ""}${isSm ? " select-trigger--sm" : ""}`;
  trigger.setAttribute("role", "combobox");
  trigger.setAttribute("aria-haspopup", "listbox");
  trigger.setAttribute("aria-expanded", "false");
  const ariaLabel = select.getAttribute("aria-label");
  if (ariaLabel) trigger.setAttribute("aria-label", ariaLabel);

  const label = document.createElement("span");
  label.className = "select-trigger-text";

  const caret = document.createElement("span");
  caret.className = "select-trigger-caret";
  caret.setAttribute("aria-hidden", "true");
  caret.innerHTML = icon("down", isPill ? 14 : 15);

  trigger.append(label, caret);

  const listbox = document.createElement("div");
  listbox.className = "select-listbox";
  listbox.setAttribute("role", "listbox");
  listbox.hidden = true;

  const entry = { select, shell, trigger, label, listbox, isPill, isSm };
  select._agSelect = entry;

  select.parentNode.insertBefore(shell, select);
  select.classList.add("select-native");
  select.tabIndex = -1;
  select.setAttribute("aria-hidden", "true");
  shell.append(trigger, select, listbox);

  function renderOptions() {
    listbox.innerHTML = Array.from(select.options)
      .map((opt, idx) => {
        const selected = idx === select.selectedIndex;
        return `<button type="button" class="select-option" role="option" data-opt-index="${idx}" aria-selected="${selected}" ${opt.disabled ? "disabled" : ""}>
          <span class="select-option-label">${escapeHtml(opt.textContent.trim())}</span>
          <span class="select-option-check" aria-hidden="true">${selected ? icon("check", 14) : ""}</span>
        </button>`;
      })
      .join("");
  }

  function openList(focusSelected = false) {
    if (select.disabled) return;
    if (activeSelectEntry === entry) {
      closeActiveSelect(false);
      return;
    }
    closeActiveSelect(false);
    renderOptions();
    activeSelectEntry = entry;
    shell.classList.add("is-open");
    trigger.setAttribute("aria-expanded", "true");
    positionSelectListbox(entry);
    const currentBtn = listbox.querySelector('.select-option[aria-selected="true"]:not(:disabled)') || listbox.querySelector(".select-option:not(:disabled)");
    currentBtn?.scrollIntoView({ block: "nearest" });
    if (focusSelected) currentBtn?.focus({ preventScroll: true });
  }

  function commitIndex(idx) {
    const opt = select.options[idx];
    if (!opt || opt.disabled) return;
    const changed = select.selectedIndex !== idx;
    select.selectedIndex = idx;
    syncEnhancedSelect(select);
    closeActiveSelect(true);
    if (changed) {
      select.dispatchEvent(new Event("input", { bubbles: true }));
      select.dispatchEvent(new Event("change", { bubbles: true }));
    }
  }

  trigger.addEventListener("click", (event) => {
    event.preventDefault();
    event.stopPropagation();
    openList(false);
  });

  trigger.addEventListener("keydown", (event) => {
    if (event.key === "ArrowDown" || event.key === "ArrowUp" || event.key === "Enter" || event.key === " ") {
      event.preventDefault();
      openList(true);
    }
  });

  listbox.addEventListener("click", (event) => {
    const btn = event.target.closest(".select-option");
    if (!btn || btn.disabled) return;
    event.preventDefault();
    event.stopPropagation();
    commitIndex(Number(btn.dataset.optIndex));
  });

  listbox.addEventListener("keydown", (event) => {
    const options = Array.from(listbox.querySelectorAll(".select-option:not(:disabled)"));
    if (!options.length) return;
    const currIdx = options.indexOf(document.activeElement);

    if (event.key === "ArrowDown") {
      event.preventDefault();
      options[(currIdx + 1) % options.length].focus();
    } else if (event.key === "ArrowUp") {
      event.preventDefault();
      options[(currIdx - 1 + options.length) % options.length].focus();
    } else if (event.key === "Home") {
      event.preventDefault();
      options[0].focus();
    } else if (event.key === "End") {
      event.preventDefault();
      options[options.length - 1].focus();
    } else if (event.key === "Enter" || event.key === " ") {
      const btn = document.activeElement?.closest?.(".select-option");
      if (btn && !btn.disabled) {
        event.preventDefault();
        commitIndex(Number(btn.dataset.optIndex));
      }
    } else if (event.key === "Tab") {
      closeActiveSelect(false);
    }
  });

  select.addEventListener("change", () => syncEnhancedSelect(select));
  syncEnhancedSelect(select);
}

function enhanceSelectsIn(root) {
  if (!root) return;
  if (root instanceof HTMLSelectElement) {
    enhanceSelect(root);
    return;
  }
  if (typeof root.querySelectorAll === "function") {
    root.querySelectorAll(".select, .select-pill > select").forEach(enhanceSelect);
  }
}

let selectEnhancerBound = false;
function ensureSelectEnhancer() {
  if (selectEnhancerBound || typeof document === "undefined") return;
  selectEnhancerBound = true;

  const observer = new MutationObserver((mutations) => {
    if (activeSelectEntry && !activeSelectEntry.shell.isConnected) {
      activeSelectEntry = null;
    }
    for (const m of mutations) {
      if (m.type === "childList") {
        for (const node of m.addedNodes) {
          if (node.nodeType === 1) enhanceSelectsIn(node);
        }
      } else if (m.type === "attributes" && m.target instanceof HTMLSelectElement && m.target._agSelect) {
        syncEnhancedSelect(m.target);
      }
    }
  });

  const start = () => {
    enhanceSelectsIn(document.body);
    observer.observe(document.body, {
      childList: true,
      subtree: true,
      attributes: true,
      attributeFilter: ["disabled", "aria-invalid"],
    });
  };

  if (document.body) start();
  else document.addEventListener("DOMContentLoaded", start, { once: true });

  document.addEventListener("click", (event) => {
    if (!activeSelectEntry) return;
    const ownerLabel = activeSelectEntry.shell.closest("label");
    if (
      !activeSelectEntry.shell.contains(event.target) &&
      !(ownerLabel && ownerLabel.contains(event.target))
    ) {
      closeActiveSelect(false);
    }
  });

  window.addEventListener(
    "keydown",
    (event) => {
      if (event.key === "Escape" && activeSelectEntry) {
        event.preventDefault();
        event.stopPropagation();
        closeActiveSelect(true);
      }
    },
    true,
  );

  window.addEventListener(
    "scroll",
    (event) => {
      if (!activeSelectEntry) return;
      if (event.target instanceof Element && event.target.closest(".select-listbox")) return;
      closeActiveSelect(false);
    },
    true,
  );

  window.addEventListener("resize", () => {
    if (activeSelectEntry) closeActiveSelect(false);
  });
}
ensureSelectEnhancer();

export function clearFormErrors(form) {
  if (!form) return;
  const scope = form.closest?.(".modal-form") || form;
  scope.querySelectorAll("[aria-invalid='true']").forEach((el) => el.removeAttribute("aria-invalid"));
  const errorBox = form.querySelector(".form-error") || scope.querySelector(".form-error");
  if (errorBox) {
    errorBox.hidden = true;
    errorBox.textContent = "";
  }
}

export function setFieldError(form, fieldOrFields, message, { focus = false } = {}) {
  if (!form) return;
  const fields = Array.isArray(fieldOrFields) ? fieldOrFields : [fieldOrFields];
  const validFields = fields.filter(Boolean);
  for (const field of validFields) {
    field.setAttribute("aria-invalid", "true");
  }
  const scope = form.closest?.(".modal-form") || form;
  const errorBox = form.querySelector(".form-error") || scope.querySelector(".form-error");
  if (errorBox) {
    errorBox.textContent = message || "请检查输入内容后重试。";
    errorBox.hidden = false;
  }
  if (focus && validFields.length) {
    const target = validFields[0]._agSelect?.trigger || validFields[0];
    target.focus?.();
  }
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

  const clearModalError = () => clearFormErrors(form);
  form.addEventListener("input", clearModalError);
  form.addEventListener("change", clearModalError);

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
