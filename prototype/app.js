import { mountAdmin } from "./admin.js";
import { api, clearAccessToken, getAccessToken, onUnauthorized, setAccessToken } from "./api.js";
import { mountEditor, openShareDialog } from "./editor.js";
import { mountParticleField } from "./particles.js";
import { hasPermission } from "./store.js";
import { clearFormErrors, escapeHtml as html, icon, passwordInput, setFieldError, timestamp } from "./ui.js";
import { runWorkspaceAction } from "./workspace-actions.js";

const app = document.querySelector("#app");
const viewKey = "diagram-workspace-view-mode";
const pageSize = 8;
const ACCOUNT_TTL_MS = 15_000;
const FOLDERS_TTL_MS = 15_000;
const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const DRAWIO_PREFETCH_ASSETS = [
  "/vendor/drawio/webapp/index.html",
  "/vendor/drawio/webapp/styles/grapheditor.css",
  "/vendor/drawio/webapp/js/bootstrap.js",
  "/vendor/drawio/webapp/js/PreConfig.js",
  "/vendor/drawio/webapp/js/main.js",
  "/vendor/drawio/webapp/js/app.min.js",
  "/vendor/drawio/webapp/js/PostConfig.js",
  "/vendor/drawio/webapp/resources/dia.txt",
  "/vendor/drawio/webapp/resources/dia_zh.txt",
  "/vendor/drawio/webapp/styles/default.xml",
];

const pages = {
  mine: "我的图",
  recycle: "回收站",
  search: "搜索流程图",
  settings: "个人设置",
};

const adminPages = {
  accounts: ["用户管理", "users", "admin.user_manage"],
  roles: ["角色权限", "shield", "admin.user_manage"],
  metadata: ["全站流程图", "database", "admin.metadata_view"],
  logs: ["操作日志", "activity", "admin.log_view"],
};

let account = null;
let accountFetchedAt = 0;
let folders = [];
let foldersFetchedAt = 0;
let foldersLoaded = false;
let cachedDiagrams = new Map();
let route = currentRoute();
let renderSeq = 0;
let drawioWarmupScheduled = false;

let sectionViewCache = {
  routeKey: "",
  diagrams: null,
  collaborations: null,
  recycle: null,
};

let releaseEditor;
let releaseAdmin;
let releaseParticles;

function resetSectionViewCache() {
  sectionViewCache = {
    routeKey: "",
    diagrams: null,
    collaborations: null,
    recycle: null,
  };
}

function resetSessionState() {
  account = null;
  accountFetchedAt = 0;
  folders = [];
  foldersFetchedAt = 0;
  foldersLoaded = false;
  cachedDiagrams = new Map();
  resetSectionViewCache();
}

function currentRouteKey(r = route) {
  return `${r.section}:${r.id}:${r.query.toString()}`;
}

function scheduleDrawioWarmup() {
  if (drawioWarmupScheduled || navigator.connection?.saveData) return;
  drawioWarmupScheduled = true;
  const run = () => {
    if (route.section === "editor" || route.section === "shared") return;
    const frag = document.createDocumentFragment();
    for (const href of DRAWIO_PREFETCH_ASSETS) {
      if (document.head.querySelector(`link[rel="prefetch"][href="${href}"]`)) continue;
      const link = document.createElement("link");
      link.rel = "prefetch";
      link.href = href;
      frag.append(link);
    }
    document.head.append(frag);
  };
  if (typeof window.requestIdleCallback === "function") {
    window.requestIdleCallback(run, { timeout: 2200 });
  } else {
    setTimeout(run, 1000);
  }
}

function createListState(storageKey) {
  const view = localStorage.getItem(storageKey) === "list" ? "list" : "grid";
  return { page: 1, sort: "updatedAt", view, storageKey };
}

const lists = {
  diagrams: createListState(viewKey),
  collaborations: createListState(viewKey + "-collaborations"),
};

function listFor(control) {
  return lists[control.closest("[data-ws-list]")?.dataset.wsList] ?? lists.diagrams;
}

function currentRoute() {
  const raw = location.hash.startsWith("#/") ? location.hash.slice(2) : "";
  const [path, query] = raw.split("?");
  const [section = "mine", id = ""] = (path || "mine").split("/");
  return { section, id: decodeURIComponent(id), query: new URLSearchParams(query) };
}

function navigate(path) {
  const hash = "#/" + path;
  if (location.hash === hash) {
    render();
    return;
  }
  location.hash = hash;
}

function toast(message) {
  if (!message) return;
  const item = document.createElement("div");
  item.className = "toast";
  item.innerHTML = icon("check", 15) + `<span>${html(message)}</span>`;
  document.querySelector("#notifications").append(item);
  setTimeout(() => item.remove(), 3200);
}

onUnauthorized((message) => {
  resetSessionState();
  if (currentRoute().section !== "shared") {
    navigate("login");
    toast(message || "登录状态已失效，请重新登录。");
  }
});

async function refreshAccount() {
  if (!getAccessToken()) {
    resetSessionState();
    return null;
  }
  const next = await api.getMe();
  if (account && next && account.id !== next.id) {
    folders = [];
    foldersFetchedAt = 0;
    foldersLoaded = false;
    cachedDiagrams = new Map();
    resetSectionViewCache();
  }
  account = next;
  accountFetchedAt = Date.now();
  return account;
}

async function ensureAccount({ force = false } = {}) {
  if (!getAccessToken()) {
    resetSessionState();
    return null;
  }
  if (!force && account && Date.now() - accountFetchedAt < ACCOUNT_TTL_MS) {
    return account;
  }
  return refreshAccount();
}

async function refreshFolders() {
  const res = await api.listFolders();
  folders = res?.items || [];
  foldersLoaded = true;
  foldersFetchedAt = Date.now();
  return folders;
}

async function ensureFolders({ force = false } = {}) {
  if (!force && foldersLoaded && Date.now() - foldersFetchedAt < FOLDERS_TTL_MS) {
    return folders;
  }
  return refreshFolders();
}

function syncSidebar() {
  const existing = app.querySelector(".sidebar");
  if (!existing || !account) return;
  const tpl = document.createElement("template");
  tpl.innerHTML = sidebar().trim();
  if (tpl.content.firstElementChild) {
    existing.replaceWith(tpl.content.firstElementChild);
  }
}

function syncTopbar(title) {
  const existing = app.querySelector(".topbar");
  if (!existing) return;
  const tpl = document.createElement("template");
  tpl.innerHTML = topbar(title).trim();
  if (tpl.content.firstElementChild) {
    existing.replaceWith(tpl.content.firstElementChild);
  }
}

function mountOrUpdateShell(title) {
  let shellEl = app.querySelector(":scope > .shell");
  if (!shellEl) {
    app.innerHTML = `<div class="shell">${sidebar()}${topbar(title)}<main class="workspace"></main></div>`;
    shellEl = app.firstElementChild;
  } else {
    syncSidebar();
    syncTopbar(title);
  }
  return shellEl.querySelector(":scope > .workspace");
}

function getOwnedCachedTitles() {
  const titles = new Set();
  for (const d of cachedDiagrams.values()) {
    if (d && d.isOwner && !d.deletedAt && d.title) {
      titles.add(String(d.title).trim());
    }
  }
  return titles;
}

async function reload(options = {}) {
  const { foldersDirty = true, accountDirty = false } = options || {};
  if (foldersDirty) {
    foldersFetchedAt = 0;
  }
  if (accountDirty) {
    accountFetchedAt = 0;
  }
  cachedDiagrams.clear();
  await render();
}

function context() {
  return {
    account,
    folders,
    cachedDiagrams,
    getOwnedCachedTitles,
    findDiagram: (id) => cachedDiagrams.get(id) ?? null,
    navigate,
    toast,
    reload,
    refreshAccount,
    syncSidebar,
  };
}

function allowed(key) {
  return hasPermission(account, key);
}

function brand(href = "#/mine") {
  return `<a class="brand-lockup" href="${href}"><span class="brand-orb">${icon("logo", 17)}</span><span>流程台</span></a>`;
}

function heroFlowSvg() {
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 420 170" fill="none" aria-hidden="true">
    <g stroke="#94a3b8" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">
      <path d="M12 86h28m76 0h42m66 0h26a10 10 0 0 0 10-10V52a10 10 0 0 1 10-10h34"/>
      <path d="M224 86h26a10 10 0 0 1 10 10v24a10 10 0 0 0 10 10h34m76-88h26m-26 88h26"/>
      <path d="m152 81 6 5-6 5m146-54 6 5-6 5m0 78 6 5-6 5"/>
    </g>
    <circle cx="12" cy="86" r="3.5" fill="#4285f4"/>
    <circle cx="408" cy="42" r="3.5" fill="#10b981"/>
    <circle cx="408" cy="130" r="3.5" fill="#f59e0b"/>
    <rect x="40" y="66" width="76" height="40" rx="20" fill="#ffffff" stroke="#10b981" stroke-width="1.6"/>
    <polygon points="191,50 225,86 191,122 157,86" fill="#121316" stroke="#121316" stroke-width="1.5"/>
    <rect x="304" y="22" width="76" height="40" rx="11" fill="#ffffff" stroke="#4285f4" stroke-width="1.6"/>
    <rect x="304" y="110" width="76" height="40" rx="11" fill="#ffffff" stroke="#f59e0b" stroke-width="1.6"/>
    <g font-size="12.5" font-weight="600" text-anchor="middle" dominant-baseline="central" font-family="inherit">
      <text x="78" y="86" fill="#065f46">发起</text>
      <text x="191" y="86" fill="#ffffff">审核</text>
      <text x="342" y="42" fill="#1d4ed8">通过</text>
      <text x="342" y="130" fill="#b45309">退回</text>
    </g>
  </svg>`;
}

function navEntry(path, label, symbol, active = false, folderColor = "") {
  const lead = folderColor
    ? `<span class="nav-folder-dot tone-${html(folderColor)}" aria-hidden="true"></span>`
    : icon(symbol, 16);
  return `<a class="nav-entry" href="#/${path}" ${active ? 'aria-current="page"' : ""}>${lead}<span class="nav-entry-text">${html(label)}</span></a>`;
}

function menuAction(actionName, label, symbol, id = "", className = "menu-item") {
  return `<button type="button" class="${className}" data-ws-action="${actionName}" data-id="${html(id)}">${symbol ? icon(symbol, 15) : ""}<span>${html(label)}</span></button>`;
}

function menu(label, entries) {
  if (!entries.length) return "";
  return `<details class="menu">
    <summary class="btn-icon btn-ghost btn-sm" aria-label="${html(label)}" title="${html(label)}">${icon("more", 16)}</summary>
    <div class="menu-popover">${entries.join("")}</div>
  </details>`;
}

function sidebar() {
  const inAdmin = route.section === "admin";
  const userNav = [
    navEntry("mine", "我的图", "files", route.section === "mine"),
    navEntry("recycle", "回收站", "trash", route.section === "recycle"),
  ].join("");

  const folderLinks = folders
    .map((folder) =>
      navEntry(
        `folder/${folder.id}`,
        folder.name,
        "folder",
        route.section === "folder" && route.id === folder.id,
        folder.color,
      ),
    )
    .join("");

  const enabledAdminPages = Object.entries(adminPages).filter(([, [, , permission]]) => allowed(permission));
  const adminNav = enabledAdminPages
    .map(([key, [label, symbol]]) =>
      navEntry(`admin/${key}`, label, symbol, route.id === key || (!route.id && key === "accounts")),
    )
    .join("");

  const switchLink = inAdmin
    ? navEntry("mine", "个人工作台", "flow")
    : account.roles.includes("Admin") && enabledAdminPages.length
      ? navEntry(`admin/${enabledAdminPages[0][0]}`, "管理后台", "shield")
      : "";

  return `<aside class="sidebar">
    ${brand()}
    <nav class="side-nav" aria-label="${inAdmin ? "管理后台" : "个人工作台"}">
      ${
        inAdmin
          ? `<div class="nav-heading">管理后台</div>${adminNav}`
          : `<div class="nav-heading">个人工作台</div>${userNav}
             <div class="nav-heading nav-heading--spaced">
               <span>我的文件夹</span>
               <button type="button" class="btn-icon btn-ghost btn-sm" style="width:24px;height:24px;" data-ws-action="new-folder" aria-label="新建文件夹" title="新建文件夹">${icon("plus", 14)}</button>
             </div>
             ${folderLinks}`
      }
    </nav>
    <div class="side-bottom">
      ${switchLink}
      ${navEntry("settings", "个人设置", "settings", route.section === "settings")}
      <details class="menu side-account">
        <summary aria-label="账号菜单">
          <span class="avatar${account.roles.includes("Admin") ? " avatar--obsidian" : ""}">${html(account.name.slice(0, 1))}</span>
          <span class="account-info">
            <strong>${html(account.name)}</strong>
            <small>@${html(account.username)} · ${account.roles.includes("Admin") ? "系统管理员" : "注册用户"}</small>
          </span>
          ${icon("down", 14)}
        </summary>
        <div class="menu-popover menu-popover--up">
          ${menuAction("password", "修改密码", "lock")}
          <div class="menu-divider"></div>
          ${menuAction("sign-out", "退出登录", "logout", "", "menu-item menu-item--danger")}
        </div>
      </details>
    </div>
  </aside>`;
}

function topbar(title) {
  const inAdmin = route.section === "admin";
  const adminStart = Object.keys(adminPages).find((sec) => allowed(adminPages[sec][2]));
  const startPage = inAdmin && adminStart ? `admin/${adminStart}` : "mine";
  return `<header class="topbar">
    <nav class="breadcrumb" aria-label="当前位置">
      <a href="#/${startPage}">${inAdmin ? "管理后台" : "工作台"}</a>
      ${icon("chevron", 13)}
      <span aria-current="page">${html(title)}</span>
    </nav>
    ${
      inAdmin
        ? ""
        : `<form class="top-search" data-ws-form="search" novalidate>
            ${icon("search", 15)}
            <input type="search" name="title" aria-label="全局搜索流程图" placeholder="搜索流程图" value="${html(route.query.get("title") ?? "")}" maxlength="100">
            <button type="submit" aria-label="搜索" title="搜索">${icon("arrow", 14)}</button>
          </form>`
    }
  </header>`;
}

function folderActions(folder) {
  return menu(`${folder.name}操作`, [
    menuAction("rename-folder", "重命名", "edit", folder.id),
    menuAction("remove-folder", "删除文件夹", "trash", folder.id, "menu-item menu-item--danger"),
  ]);
}

function folderCard(folder) {
  return `<article class="folder-card">
    <a href="#/folder/${html(folder.id)}">
      <span class="folder-icon tone-${html(folder.color)}">${icon("folder", 19)}</span>
      <span class="folder-label">
        <strong>${html(folder.name)}</strong>
        <small class="num">${folder.diagramCount ?? 0} 张图</small>
      </span>
    </a>
    ${folderActions(folder)}
  </article>`;
}

function diagramActions(diagram) {
  const owner = Boolean(diagram.isOwner);
  const canEdit = Boolean(diagram.canEdit);
  const entries = [];
  if (owner && canEdit) {
    entries.push(
      menuAction("rename-diagram", "重命名", "edit", diagram.id),
      menuAction("move-diagram", "移动到文件夹", "folder", diagram.id),
    );
  }
  if (canEdit && allowed("diagram.create")) {
    entries.push(menuAction("copy-diagram", "复制", "copy", diagram.id));
  }
  if (owner && (allowed("diagram.share") || allowed("diagram.transfer"))) {
    entries.push(menuAction("share", "分享与协作者", "link", diagram.id));
  }
  if (owner && allowed("diagram.delete_own")) {
    if (entries.length) entries.push('<div class="menu-divider"></div>');
    entries.push(menuAction("recycle-diagram", "移入回收站", "trash", diagram.id, "menu-item menu-item--danger"));
  }
  return menu(`${diagram.title}操作`, entries);
}

function diagramLocation(diagram) {
  if (!diagram.isOwner) {
    const editLabel = diagram.canEdit ? "可编辑" : "仅查看";
    return `${diagram.owner?.name ?? "协作者"} · ${editLabel}`;
  }
  return diagram.folderName || "根目录";
}

function renderCoverPreview(diagram, compact = false) {
  if (diagram.thumbnail) {
    return compact
      ? `<img class="table-thumb-img" src="${html(diagram.thumbnail)}" alt="" loading="lazy">`
      : `<img class="cover-thumb-img" src="${html(diagram.thumbnail)}" alt="" loading="lazy">`;
  }
  return compact
    ? icon("flow", 15)
    : `<div class="cover-empty">${icon("flow", 28)}</div>`;
}

function diagramCard(diagram) {
  const href = `#/editor/${html(diagram.id)}`;
  const isOwner = Boolean(diagram.isOwner);
  const ver = diagram.currentVersion;
  const links = isOwner ? diagram.activeShareLinkCount || 0 : 0;
  const collabs = isOwner ? diagram.collaboratorCount || 0 : 0;
  const canEdit = Boolean(diagram.canEdit);
  const coverClass = diagram.showGrid !== false ? "diagram-cover diagram-cover--grid" : "diagram-cover";

  const leftPill = isOwner
    ? `<span class="cover-pill">${html(diagramLocation(diagram))}</span>`
    : `<span class="cover-pill ${canEdit ? "cover-pill--accent" : ""}">${canEdit ? "可编辑" : "仅查看"}</span>`;

  const rightPill =
    isOwner && (links || collabs)
      ? `<span class="cover-pill cover-pill--accent">${links ? `${icon("link", 11)}${links}` : ""}${links && collabs ? " · " : ""}${collabs ? `${icon("users", 11)}${collabs}` : ""}</span>`
      : "";

  return `<article class="diagram-card">
    <a class="${coverClass}" href="${href}" aria-label="打开${html(diagram.title)}">
      ${renderCoverPreview(diagram, false)}
      <div class="cover-top-row">${leftPill}${rightPill}</div>
      <span class="cover-open-pill">${canEdit ? "打开画布" : "只读打开"} ${icon("arrow", 12)}</span>
    </a>
    <div class="diagram-foot">
      <a class="diagram-info" href="${href}">
        <span class="diagram-title">${html(diagram.title)}</span>
        <span class="diagram-meta">
          <span class="diagram-meta-loc">${html(diagramLocation(diagram))}</span>
          <span>·</span>
          <span class="num diagram-meta-time">${timestamp(diagram.updatedAt)}</span>
          ${ver >= 1 ? `<span>·</span><span class="mono diagram-meta-ver">v${ver}</span>` : ""}
        </span>
      </a>
      ${diagramActions(diagram)}
    </div>
  </article>`;
}

function diagramTable(diagrams, footerHtml = "") {
  return `<div class="surface"><div class="table-scroll"><table class="data-table">
    <thead><tr>
      <th scope="col" style="width:37%;">名称</th>
      <th scope="col" style="width:24%;">位置 / 协作权限</th>
      <th scope="col" style="width:10%;">版本</th>
      <th scope="col" style="width:19%;">更新时间</th>
      <th scope="col" class="col-right" style="width:10%;">操作</th>
    </tr></thead>
    <tbody>${diagrams
      .map((d) => {
        const ver = d.currentVersion;
        const thumbClass = d.showGrid !== false ? "table-thumb table-thumb--grid" : "table-thumb";
        return `<tr>
          <td>
            <a class="table-diagram-link" href="#/editor/${html(d.id)}">
              <span class="${thumbClass}" aria-hidden="true">${renderCoverPreview(d, true)}</span>
              <span style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">${html(d.title)}</span>
            </a>
          </td>
          <td class="cell-nowrap">${html(diagramLocation(d))}</td>
          <td class="cell-nowrap">${ver >= 1 ? `<span class="badge badge--mono">v${ver}</span>` : "—"}</td>
          <td class="cell-nowrap mono" style="font-size:12px;color:var(--ink-muted);">${timestamp(d.updatedAt)}</td>
          <td class="col-right">${diagramActions(d) || "—"}</td>
        </tr>`;
      })
      .join("")}</tbody>
  </table></div>${footerHtml}</div>`;
}

function emptyState(symbol, title, description, extra = "") {
  return `<div class="empty-state">
    <span class="empty-orb" aria-hidden="true">${icon(symbol, 22)}</span>
    <h3>${html(title)}</h3>
    <p>${html(description)}</p>
    ${extra}
  </div>`;
}

function buildPageItems(current, totalPages) {
  if (totalPages <= 7) {
    return Array.from({ length: totalPages }, (_, idx) => idx + 1);
  }
  if (current <= 4) {
    return [1, 2, 3, 4, 5, "…", totalPages];
  }
  if (current >= totalPages - 3) {
    return [1, "…", totalPages - 4, totalPages - 3, totalPages - 2, totalPages - 1, totalPages];
  }
  return [1, "…", current - 1, current, current + 1, "…", totalPages];
}

function serverPagination(total, page, totalPages, floating = false) {
  const last = Math.max(1, totalPages || Math.ceil(total / pageSize));
  const safe = Math.min(Math.max(1, page), last);
  const itemsHtml = buildPageItems(safe, last)
    .map((item) =>
      item === "…"
        ? '<span class="page-ellipsis" aria-hidden="true">…</span>'
        : `<button class="page-btn" type="button" data-ws-page="${item}" aria-label="第 ${item} 页" ${item === safe ? 'aria-current="page"' : ""}>${item}</button>`,
    )
    .join("");
  return `<nav class="pagination${floating ? " pagination--floating" : ""}" aria-label="分页">
    <span class="num">共 ${total} 条 · 第 ${safe} / ${last} 页</span>
    <div class="pagination-controls">
      <button class="page-btn" type="button" data-ws-page="${safe - 1}" aria-label="上一页" ${safe <= 1 ? "disabled" : ""}>${icon("left", 14)}</button>
      ${itemsHtml}
      <button class="page-btn" type="button" data-ws-page="${safe + 1}" aria-label="下一页" ${safe >= last ? "disabled" : ""}>${icon("chevron", 14)}</button>
    </div>
  </nav>`;
}

function renderDiagramListBody(paged, empty, { listName = "diagrams", paginated = true } = {}) {
  const list = lists[listName];
  const shown = paged.items || [];
  const total = paged.total ?? shown.length;

  for (const item of shown) {
    cachedDiagrams.set(item.id, item);
  }

  const pagerHtml = paginated ? serverPagination(total, paged.page, paged.totalPages, list.view === "grid") : "";

  return shown.length
    ? list.view === "grid"
      ? `<div class="diagram-grid">${shown.map(diagramCard).join("")}</div>${pagerHtml}`
      : diagramTable(shown, pagerHtml)
    : empty;
}

function diagramSection(paged, empty, { heading = "流程图", listName = "diagrams", paginated = true } = {}) {
  const list = lists[listName];
  const shown = paged.items || [];
  const total = paged.total ?? shown.length;
  const options = { heading, listName, paginated };
  sectionViewCache[listName] = { paged, empty, options };

  const contentHtml = renderDiagramListBody(paged, empty, options);

  return `<section class="section" data-ws-list="${listName}" aria-labelledby="${listName}-heading">
    <div class="section-head">
      <h2 id="${listName}-heading">${html(heading)}<span class="section-count" aria-hidden="true" data-ws-count>${total}</span></h2>
      <div class="toolbar">
        <label class="select-pill">${icon("sort", 14)}
          <select name="sort" data-ws-change="sort" aria-label="排序方式">
            <option value="updatedAt" ${list.sort === "updatedAt" ? "selected" : ""}>最近更新</option>
            <option value="createdAt" ${list.sort === "createdAt" ? "selected" : ""}>最近创建</option>
            <option value="title" ${list.sort === "title" ? "selected" : ""}>按名称</option>
          </select>
        </label>
        <div class="view-toggle" aria-label="视图方式">
          <button type="button" aria-pressed="${list.view === "grid"}" aria-label="网格视图" title="网格视图" data-ws-view="grid">${icon("grid", 15)}</button>
          <button type="button" aria-pressed="${list.view === "list"}" aria-label="列表视图" title="列表视图" data-ws-view="list">${icon("list", 15)}</button>
        </div>
      </div>
    </div>
    <div data-ws-list-body>${contentHtml}</div>
  </section>`;
}

function pageHeading(title, description, buttons = "") {
  return `<div class="page-head"><div><h1>${html(title)}</h1><p>${html(description)}</p></div><div class="page-head-actions">${buttons}</div></div>`;
}

function createButton(folderId = "", large = false) {
  return allowed("diagram.create")
    ? `<button type="button" class="btn btn-primary${large ? " btn-lg" : ""}" data-ws-action="new-diagram" data-id="${html(folderId)}">${icon("plus", 15)}<span>新建流程图</span></button>`
    : "";
}

function workspaceHome(minePaged, collabPaged) {
  const importButton = allowed("diagram.create")
    ? `<button type="button" class="btn btn-secondary btn-lg" data-ws-action="import-diagram">${icon("upload", 15)}<span>导入 .drawio</span></button>`
    : "";

  return `<section class="home-hero">
    <canvas class="hero-canvas" data-particle-canvas="hero" aria-hidden="true"></canvas>
    <div class="hero-content">
      <h1>我的图</h1>
      <p>创建、整理和分享你的流程图</p>
      <div class="hero-actions">${createButton("", true)}${importButton}</div>
    </div>
    <div class="hero-graphic">${heroFlowSvg()}</div>
  </section>

  <section class="section">
    <div class="section-head">
      <h2>文件夹<span class="section-count">${folders.length}</span></h2>
      <button type="button" class="btn btn-ghost btn-sm" data-ws-action="new-folder">${icon("folderPlus", 15)}<span>新建文件夹</span></button>
    </div>
    ${
      folders.length
        ? `<div class="folders">${folders.map(folderCard).join("")}</div>`
        : emptyState("folder", "还没有文件夹", "新建文件夹来整理流程图。")
    }
  </section>

  ${diagramSection(minePaged, emptyState("flow", "还没有流程图", "新建或导入一张图开始使用。", createButton()), {
    heading: "流程图",
    listName: "diagrams",
    paginated: true,
  })}

  ${diagramSection(collabPaged, emptyState("users", "还没有协作流程图", "其他用户授权后，相关流程图会出现在这里。"), {
    heading: "我的协作",
    listName: "collaborations",
    paginated: true,
  })}`;
}

function renderRecycleBody(recycledPaged, keyword = "") {
  const shown = recycledPaged.items || [];
  for (const item of shown) {
    cachedDiagrams.set(item.id, item);
  }

  return shown.length
    ? `<div class="surface" data-ws-list="diagrams"><div class="table-scroll"><table class="data-table">
        <thead><tr>
          <th scope="col" style="width:36%;">名称</th>
          <th scope="col" style="width:24%;">移入时间</th>
          <th scope="col" style="width:16%;">剩余天数</th>
          <th scope="col" class="col-right" style="width:24%;">操作</th>
        </tr></thead>
        <tbody>${shown
          .map(
            (d) => `<tr>
              <td class="cell-title">${html(d.title)}</td>
              <td class="cell-nowrap mono" style="font-size:12px;color:var(--ink-muted);">${timestamp(d.deletedAt)}</td>
              <td class="cell-nowrap"><span class="badge ${d.remainingDays <= 5 ? "badge--warn badge-dot" : ""} num">${d.remainingDays} 天</span></td>
              <td class="col-right"><div class="row-actions">
                ${allowed("diagram.restore") ? `<button type="button" class="btn btn-secondary btn-sm" data-ws-action="restore-diagram" data-id="${html(d.id)}">${icon("restore", 13)}<span>还原</span></button>` : ""}
                ${allowed("diagram.delete_own") ? `<button type="button" class="btn btn-danger-ghost btn-sm" data-ws-action="purge-diagram" data-id="${html(d.id)}">彻底删除</button>` : ""}
              </div></td>
            </tr>`,
          )
          .join("")}</tbody>
      </table></div>${serverPagination(recycledPaged.total, recycledPaged.page, recycledPaged.totalPages, false)}</div>`
    : keyword
      ? emptyState(
          "search",
          "没有找到匹配的已删除流程图",
          "试试更换关键字，或重置筛选查看全部回收站记录。",
          '<button type="button" class="btn btn-secondary" data-ws-action="reset-recycle-search">清空筛选</button>',
        )
      : emptyState("trash", "回收站为空", "移除的流程图会出现在这里。");
}

function recyclePage(recycledPaged, keyword = "") {
  sectionViewCache.recycle = { paged: recycledPaged, keyword };
  return `${pageHeading("回收站", "已删除的流程图保留 30 天，期间可以还原。")}
    <form class="filter-bar" data-ws-form="recycle-search" novalidate>
      <label class="field field--wide">
        <span class="field-label">搜索回收站</span>
        <input class="input" type="search" name="keyword" value="${html(keyword)}" placeholder="输入流程图名称关键字" maxlength="100">
      </label>
      <div class="filter-bar-actions">
        <button type="submit" class="btn btn-primary">查询</button>
        <button type="button" class="btn btn-secondary" data-ws-action="reset-recycle-search">重置</button>
      </div>
    </form>
    <div data-ws-list-body data-ws-recycle-body>${renderRecycleBody(recycledPaged, keyword)}</div>`;
}

function searchPage(searchPaged) {
  const title = route.query.get("title") ?? "";
  const folder = route.query.get("folder") ?? "";
  const start = route.query.get("start") ?? "";
  const end = route.query.get("end") ?? "";

  return `${pageHeading("搜索流程图", "搜索你拥有或参与协作的流程图。")}
    <form class="filter-bar" data-ws-form="search" novalidate>
      <label class="field field--wide">
        <span class="field-label">标题</span>
        <input class="input" type="search" name="title" value="${html(title)}" placeholder="输入关键字" maxlength="100">
      </label>
      <label class="field">
        <span class="field-label">所属文件夹</span>
        <select class="select" name="folder">
          <option value="">全部位置</option>
          <option value="root" ${folder === "root" ? "selected" : ""}>根目录</option>
          ${folders.map((item) => `<option value="${html(item.id)}" ${folder === item.id ? "selected" : ""}>${html(item.name)}</option>`).join("")}
        </select>
      </label>
      <label class="field">
        <span class="field-label">创建起始日期</span>
        <input class="input" type="date" name="start" value="${html(start)}">
      </label>
      <label class="field">
        <span class="field-label">创建结束日期</span>
        <input class="input" type="date" name="end" value="${html(end)}">
      </label>
      <div class="filter-bar-actions">
        <button type="submit" class="btn btn-primary">筛选</button>
        <button type="button" class="btn btn-secondary" data-ws-action="reset-search">重置</button>
      </div>
      <p class="form-error filter-bar-error" role="alert" hidden></p>
    </form>
    ${diagramSection(searchPaged, emptyState("search", "没有找到匹配的流程图", "试试更换关键字或调整筛选条件。"), {
      heading: "搜索结果",
      listName: "diagrams",
      paginated: true,
    })}`;
}

function settingsPage() {
  const showGrid = Boolean(account.preferences?.defaultShowGrid);
  return `${pageHeading("个人设置", "调整绘图偏好与账号设置。")}
    <div class="settings-stack">
      <section class="settings-card">
        <div class="settings-card-head">
          <h2>绘图偏好</h2>
          <p>此设置应用于之后新建的流程图，不改动已有图的网格状态。</p>
        </div>
        <div class="settings-row">
          <div>
            <strong>新建流程图时默认显示网格</strong>
            <p>开启后，新创建的画布将默认启用参考网格线。</p>
          </div>
          <button type="button" class="switch" role="switch" aria-checked="${showGrid}" aria-label="新建流程图时默认显示网格" data-ws-toggle="grid"></button>
        </div>
        <div class="grid-preview-strip" aria-hidden="true">
          <div class="grid-preview-box${showGrid ? " grid-preview-box--active" : ""}">
            <span>参考网格画布</span>
            <span class="grid-swatch grid-swatch--dots"></span>
          </div>
          <div class="grid-preview-box${!showGrid ? " grid-preview-box--active" : ""}">
            <span>纯净无网格画布</span>
            <span class="grid-swatch"></span>
          </div>
        </div>
      </section>

      <section class="settings-card">
        <div class="settings-card-head">
          <h2>账号与安全</h2>
          <p>查看当前账号信息或修改登录密码。</p>
        </div>
        <div class="settings-row">
          <div class="person-cell">
            <span class="avatar${account.roles.includes("Admin") ? " avatar--obsidian" : ""}" style="width:40px;height:40px;font-size:15px;">${html(account.name.slice(0, 1))}</span>
            <div>
              <strong>${html(account.name)}</strong>
              <p class="mono">账号 @${html(account.username)} · ${account.roles.map((r) => (r === "Admin" ? "系统管理员" : "注册用户")).join(" / ")}</p>
            </div>
          </div>
          <button type="button" class="btn btn-secondary" data-ws-action="password">${icon("lock", 14)}<span>修改密码</span></button>
        </div>
      </section>
    </div>`;
}

function renderLogin() {
  app.innerHTML = `<div class="login-page">
    <div class="login-art">
      <canvas class="login-art-canvas" data-particle-canvas="login" aria-hidden="true"></canvas>
      <div class="login-art-top">${brand("#/login")}</div>
      <div class="login-art-mid">${heroFlowSvg()}</div>
      <div class="login-art-foot">
        <h2>从第一张流程图开始</h2>
        <p>轻松绘制、整理与分享你的流程图，随时回溯历史版本。</p>
      </div>
    </div>
    <main class="login-main">
      <form class="login-form" data-ws-form="login" novalidate>
        <h1>登录流程台</h1>
        <p>输入你的账号与密码进入工作台</p>
        <label class="field">
          <span class="field-label">登录账号</span>
          <input class="input" name="username" required maxlength="24" autocomplete="username" placeholder="请输入账号" autofocus>
        </label>
        <label class="field">
          <span class="field-label">登录密码</span>
          ${passwordInput({ name: "password", autocomplete: "current-password", placeholder: "请输入密码" })}
        </label>
        <p class="form-error" role="alert" hidden></p>
        <button type="submit" class="btn btn-primary btn-lg" style="width:100%;">登录</button>
      </form>
    </main>
  </div>`;

  const loginCanvas = app.querySelector('[data-particle-canvas="login"]');
  if (loginCanvas) {
    releaseParticles = mountParticleField(loginCanvas, {
      density: 1.05,
      maxAlpha: 0.78,
      interactive: true,
      ringHalo: true,
    });
  }
}

function standalone(symbol, title, description, button = "") {
  app.innerHTML = `<main class="standalone-shell">
    <div class="standalone-card">
      <span class="empty-orb">${icon(symbol, 22)}</span>
      <h1>${html(title)}</h1>
      <p>${html(description)}</p>
      ${button}
    </div>
  </main>`;
}

async function showShared(seq) {
  const token = route.id;
  if (!token) {
    standalone("link", "该分享链接无效", "链接地址不完整，请核对分享链接后重试。");
    return;
  }

  try {
    const view = await api.getPublicShare(token);
    if (seq !== renderSeq) return;

    app.innerHTML = '<main id="editor-root"></main>';
    releaseEditor = mountEditor(app.firstElementChild, {
      ...context(),
      account: null,
      mode: "guest",
      readonlyLabel: view.readonlyLabel,
      diagram: {
        title: view.title,
        theme: view.theme,
        xml: view.xml,
        showGrid: view.showGrid,
        currentVersion: view.versionNumber,
      },
    });
  } catch (err) {
    if (seq !== renderSeq) return;
    if (err?.status === 403) {
      standalone(
        "lock",
        "当前身份无法访问分享链接",
        err.message || "请退出登录或使用未登录的独立浏览器窗口查看。",
        getAccessToken() ? '<a class="btn btn-primary" href="#/mine">返回个人工作台</a>' : "",
      );
      return;
    }
    standalone(
      "link",
      "该分享链接已失效",
      err.message || "链接可能已过期、被撤销，或所属流程图已移入回收站。",
    );
  }
}

function cleanupActiveViews() {
  releaseEditor?.();
  releaseEditor = undefined;
  releaseAdmin?.();
  releaseAdmin = undefined;
  releaseParticles?.();
  releaseParticles = undefined;
}

async function fetchPagedWithClamp(listState, fetcher) {
  let paged = await fetcher(listState.page);
  if (paged.total > 0 && paged.page > paged.totalPages) {
    listState.page = paged.totalPages;
    paged = await fetcher(listState.page);
  }
  listState.page = Math.min(Math.max(1, paged.page || 1), Math.max(1, paged.totalPages || 1));
  return paged;
}

function wrapOutcome(promise) {
  return promise.then(
    (value) => ({ ok: true, value }),
    (error) => ({ ok: false, error }),
  );
}

function updateListViewInPlace(listName) {
  const entry = sectionViewCache.routeKey === currentRouteKey() ? sectionViewCache[listName] : null;
  const sectionEl = app.querySelector(`section[data-ws-list="${listName}"]`);
  const bodyEl = sectionEl?.querySelector("[data-ws-list-body]");
  if (!entry || !sectionEl || !bodyEl) {
    render();
    return;
  }
  closeOpenMenus();
  const view = lists[listName].view;
  for (const btn of sectionEl.querySelectorAll("[data-ws-view]")) {
    btn.setAttribute("aria-pressed", String(btn.dataset.wsView === view));
  }
  bodyEl.innerHTML = renderDiagramListBody(entry.paged, entry.empty, entry.options);
}

async function refreshPartialList(listName) {
  const expectedKey = currentRouteKey();
  if (sectionViewCache.routeKey !== expectedKey) {
    await render();
    return;
  }

  if (route.section === "recycle") {
    const bodyEl = app.querySelector("[data-ws-recycle-body]");
    if (!bodyEl) {
      await render();
      return;
    }
    const seq = ++renderSeq;
    closeOpenMenus();
    bodyEl.setAttribute("aria-busy", "true");
    const recycleKeyword = (route.query.get("keyword") ?? "").trim();
    try {
      const recycledPaged = await fetchPagedWithClamp(lists.diagrams, (p) =>
        api.listRecycleBin(p, pageSize, recycleKeyword),
      );
      if (seq !== renderSeq || !bodyEl.isConnected) return;
      sectionViewCache.recycle = { paged: recycledPaged, keyword: recycleKeyword };
      bodyEl.innerHTML = renderRecycleBody(recycledPaged, recycleKeyword);
    } catch (err) {
      if (seq === renderSeq) toast(err.message);
    } finally {
      if (seq === renderSeq && bodyEl.isConnected) bodyEl.removeAttribute("aria-busy");
    }
    return;
  }

  const entry = sectionViewCache[listName];
  const sectionEl = app.querySelector(`section[data-ws-list="${listName}"]`);
  const bodyEl = sectionEl?.querySelector("[data-ws-list-body]");
  if (!entry || !sectionEl || !bodyEl) {
    await render();
    return;
  }

  const seq = ++renderSeq;
  closeOpenMenus();
  bodyEl.setAttribute("aria-busy", "true");
  try {
    let nextPaged;
    if (listName === "collaborations") {
      nextPaged = await fetchPagedWithClamp(lists.collaborations, (p) =>
        api.listDiagrams({
          scope: "collaborated",
          sortBy: lists.collaborations.sort,
          page: p,
          pageSize,
        }),
      );
    } else if (route.section === "folder") {
      nextPaged = await fetchPagedWithClamp(lists.diagrams, (p) =>
        api.listDiagrams({
          scope: "owned",
          folderId: route.id,
          sortBy: lists.diagrams.sort,
          page: p,
          pageSize,
        }),
      );
    } else if (route.section === "search") {
      nextPaged = await fetchPagedWithClamp(lists.diagrams, (p) =>
        api.listDiagrams({
          scope: "all",
          keyword: route.query.get("title") ?? "",
          folderId: route.query.get("folder") ?? "",
          createdFrom: route.query.get("start") ?? "",
          createdTo: route.query.get("end") ?? "",
          sortBy: lists.diagrams.sort,
          page: p,
          pageSize,
        }),
      );
    } else {
      nextPaged = await fetchPagedWithClamp(lists.diagrams, (p) =>
        api.listDiagrams({
          scope: "owned",
          sortBy: lists.diagrams.sort,
          page: p,
          pageSize,
        }),
      );
    }

    if (seq !== renderSeq || !bodyEl.isConnected) return;
    entry.paged = nextPaged;
    const total = nextPaged.total ?? (nextPaged.items || []).length;
    const countEl = sectionEl.querySelector("[data-ws-count]");
    if (countEl) countEl.textContent = String(total);
    bodyEl.innerHTML = renderDiagramListBody(nextPaged, entry.empty, entry.options);
  } catch (err) {
    if (seq === renderSeq) toast(err.message);
  } finally {
    if (seq === renderSeq && bodyEl.isConnected) bodyEl.removeAttribute("aria-busy");
  }
}

async function render() {
  const seq = ++renderSeq;

  route = currentRoute();
  document.title = "流程台 · 在线流程图管理系统";

  if (route.section === "shared") {
    cleanupActiveViews();
    resetSectionViewCache();
    await showShared(seq);
    return;
  }

  const token = getAccessToken();
  if (!token || route.section === "login") {
    cleanupActiveViews();
    resetSectionViewCache();
    if (!token) resetSessionState();
    renderLogin();
    return;
  }

  if (route.section === "editor") {
    cleanupActiveViews();
    resetSectionViewCache();
    foldersFetchedAt = 0;

    const [accRes, detailRes] = await Promise.all([
      wrapOutcome(ensureAccount()),
      wrapOutcome(api.getDiagram(route.id)),
    ]);
    if (seq !== renderSeq) return;

    if (!accRes.ok || !accRes.value) {
      clearAccessToken();
      resetSessionState();
      renderLogin();
      return;
    }

    if (!detailRes.ok) {
      standalone(
        "lock",
        "无法打开流程图",
        detailRes.error?.message || "该流程图可能已删除，或当前账号没有访问权限。",
        '<a class="btn btn-primary" href="#/mine">回到我的图</a>',
      );
      return;
    }

    const detail = detailRes.value;
    app.innerHTML = '<main id="editor-root"></main>';
    releaseEditor = mountEditor(app.firstElementChild, {
      ...context(),
      diagram: detail,
      mode: detail.canEdit ? "edit" : "view",
      readonlyLabel: detail.accessLevel === "view" ? "仅可查看" : "只读预览",
    });
    return;
  }

  if (route.section === "admin") {
    cleanupActiveViews();
    resetSectionViewCache();

    const [accRes, foldersRes] = await Promise.all([
      wrapOutcome(ensureAccount()),
      wrapOutcome(ensureFolders()),
    ]);
    if (seq !== renderSeq) return;

    if (!accRes.ok || !accRes.value) {
      clearAccessToken();
      resetSessionState();
      renderLogin();
      return;
    }

    if (!account.roles.includes("Admin")) {
      standalone(
        "shield",
        "无法进入管理后台",
        "当前账号没有系统管理员权限。",
        '<a class="btn btn-primary" href="#/mine">回到我的图</a>',
      );
      return;
    }

    if (!foldersRes.ok) {
      toast(foldersRes.error?.message);
    }

    const adminKey = adminPages[route.id] ? route.id : "accounts";
    const title = adminPages[adminKey]?.[0] ?? "管理后台";
    const workspaceEl = mountOrUpdateShell(title);
    workspaceEl.innerHTML = "";
    releaseAdmin = mountAdmin(workspaceEl, {
      ...context(),
      section: adminKey,
    });
    scheduleDrawioWarmup();
    return;
  }

  const isHome = route.section === "mine" || (!pages[route.section] && route.section !== "folder");
  const canQueryFolder =
    route.section === "folder" &&
    UUID_RE.test(route.id) &&
    (!foldersLoaded || Date.now() - foldersFetchedAt >= FOLDERS_TTL_MS || folders.some((f) => f.id === route.id));

  let sectionDataPromise;
  if (isHome) {
    sectionDataPromise = Promise.all([
      fetchPagedWithClamp(lists.diagrams, (p) =>
        api.listDiagrams({
          scope: "owned",
          sortBy: lists.diagrams.sort,
          page: p,
          pageSize,
        }),
      ),
      fetchPagedWithClamp(lists.collaborations, (p) =>
        api.listDiagrams({
          scope: "collaborated",
          sortBy: lists.collaborations.sort,
          page: p,
          pageSize,
        }),
      ),
    ]);
  } else if (route.section === "folder") {
    sectionDataPromise = canQueryFolder
      ? fetchPagedWithClamp(lists.diagrams, (p) =>
          api.listDiagrams({
            scope: "owned",
            folderId: route.id,
            sortBy: lists.diagrams.sort,
            page: p,
            pageSize,
          }),
        )
      : Promise.resolve(null);
  } else if (route.section === "recycle") {
    const recycleKeyword = (route.query.get("keyword") ?? "").trim();
    sectionDataPromise = fetchPagedWithClamp(lists.diagrams, (p) =>
      api.listRecycleBin(p, pageSize, recycleKeyword),
    );
  } else if (route.section === "search") {
    sectionDataPromise = fetchPagedWithClamp(lists.diagrams, (p) =>
      api.listDiagrams({
        scope: "all",
        keyword: route.query.get("title") ?? "",
        folderId: route.query.get("folder") ?? "",
        createdFrom: route.query.get("start") ?? "",
        createdTo: route.query.get("end") ?? "",
        sortBy: lists.diagrams.sort,
        page: p,
        pageSize,
      }),
    );
  } else {
    sectionDataPromise = Promise.resolve(null);
  }

  const [accRes, foldersRes, dataRes] = await Promise.all([
    wrapOutcome(ensureAccount()),
    wrapOutcome(ensureFolders()),
    wrapOutcome(sectionDataPromise),
  ]);
  if (seq !== renderSeq) return;

  if (!accRes.ok || !accRes.value) {
    cleanupActiveViews();
    clearAccessToken();
    resetSessionState();
    renderLogin();
    return;
  }

  if (!foldersRes.ok) {
    toast(foldersRes.error?.message);
    return;
  }
  if (!dataRes.ok) {
    toast(dataRes.error?.message);
    return;
  }

  cleanupActiveViews();
  resetSectionViewCache();
  sectionViewCache.routeKey = currentRouteKey();

  const activeFolder = route.section === "folder" ? folders.find((f) => f.id === route.id) : null;
  const title = activeFolder?.name ?? pages[route.section] ?? "我的图";

  let bodyHtml = "";
  if (isHome) {
    const [minePaged, collabPaged] = dataRes.value;
    bodyHtml = workspaceHome(minePaged, collabPaged);
  } else if (route.section === "folder") {
    if (!activeFolder || !dataRes.value) {
      bodyHtml = emptyState(
        "folder",
        "文件夹不存在",
        "此文件夹可能已被删除。",
        '<a class="btn btn-primary" href="#/mine">回到我的图</a>',
      );
    } else {
      bodyHtml =
        pageHeading(activeFolder.name, "管理此文件夹下的流程图。", createButton(activeFolder.id) + folderActions(activeFolder)) +
        diagramSection(
          dataRes.value,
          emptyState("folder", "此文件夹暂无流程图", "可以在这里新建图，或从其他位置移入。", createButton(activeFolder.id)),
        );
    }
  } else if (route.section === "recycle") {
    bodyHtml = recyclePage(dataRes.value, (route.query.get("keyword") ?? "").trim());
  } else if (route.section === "search") {
    bodyHtml = searchPage(dataRes.value);
  } else if (route.section === "settings") {
    bodyHtml = settingsPage();
  }

  const workspaceEl = mountOrUpdateShell(title);
  workspaceEl.innerHTML = bodyHtml;

  const heroCanvas = workspaceEl.querySelector('[data-particle-canvas="hero"]');
  if (heroCanvas) {
    releaseParticles = mountParticleField(heroCanvas, {
      density: 0.9,
      maxAlpha: 0.62,
      interactive: true,
      ringHalo: false,
    });
  }

  scheduleDrawioWarmup();
}

app.addEventListener("click", async (event) => {
  const summary = event.target.closest(".menu > summary");
  if (summary && app.contains(summary)) {
    const details = summary.parentElement;
    if (details instanceof HTMLDetailsElement && details.classList.contains("menu")) {
      event.preventDefault();
      if (details.open) {
        closeMenu(details);
      } else {
        closeOpenMenus(details);
        openMenu(details);
      }
      return;
    }
  }

  const control = event.target.closest("[data-ws-action],[data-ws-page],[data-ws-view],[data-ws-toggle]");
  if (!control || control.disabled) return;
  const { wsAction, id, wsPage, wsView, wsToggle } = control.dataset;

  if (wsPage) {
    const listName = control.closest("[data-ws-list]")?.dataset.wsList || "diagrams";
    (lists[listName] ?? lists.diagrams).page = Number(wsPage);
    await refreshPartialList(listName);
    return;
  }
  if (wsView) {
    const listName = control.closest("[data-ws-list]")?.dataset.wsList || "diagrams";
    const list = lists[listName] ?? lists.diagrams;
    if (list.view !== wsView) {
      list.view = wsView;
      localStorage.setItem(list.storageKey, list.view);
      updateListViewInPlace(listName);
    }
    return;
  }
  if (wsToggle === "grid") {
    const next = control.getAttribute("aria-checked") !== "true";
    control.disabled = true;
    try {
      const prefs = await api.updatePreferences(next);
      if (account) {
        account.preferences = prefs;
        accountFetchedAt = Date.now();
      }
      await render();
      toast("网格显示设置已更新");
    } catch (e) {
      control.disabled = false;
      toast(e.message);
    }
    return;
  }

  const parentMenu = control.closest("details.menu");
  if (parentMenu) {
    closeMenu(parentMenu);
  } else {
    control.closest("details")?.removeAttribute("open");
  }

  if (wsAction === "reset-search") {
    lists.diagrams.page = 1;
    navigate("search");
    return;
  }

  if (wsAction === "reset-recycle-search") {
    lists.diagrams.page = 1;
    const input = app.querySelector('form[data-ws-form="recycle-search"] input[name="keyword"]');
    if (input) input.value = "";
    navigate("recycle");
    return;
  }

  if (wsAction === "sign-out") {
    control.disabled = true;
    try {
      await api.logout();
    } catch {
      // ignore
    }
    clearAccessToken();
    resetSessionState();
    navigate("login");
    toast("已安全退出登录");
    return;
  }

  if (wsAction === "share") {
    control.disabled = true;
    try {
      await openShareDialog(id, context());
    } finally {
      if (control.isConnected) control.disabled = false;
    }
    return;
  }

  const asyncLock = wsAction === "restore-diagram";
  if (asyncLock) control.disabled = true;
  try {
    await runWorkspaceAction(wsAction, id, context());
  } catch (error) {
    toast(error.message);
  } finally {
    if (asyncLock && control.isConnected) control.disabled = false;
  }
});

app.addEventListener("submit", async (event) => {
  const form = event.target;
  if (form.dataset.wsForm === "search") {
    event.preventDefault();
    const query = new URLSearchParams();
    for (const [key, value] of new FormData(form)) {
      if (String(value).trim()) query.set(key, String(value).trim());
    }
    const err = form.querySelector(".filter-bar-error");
    if (query.get("start") && query.get("end") && query.get("start") > query.get("end")) {
      setFieldError(form, form.elements.end, "结束日期不能早于起始日期。", { focus: true });
      return;
    }
    clearFormErrors(form);
    lists.diagrams.page = 1;
    navigate(query.size ? `search?${query}` : "search");
  }

  if (form.dataset.wsForm === "recycle-search") {
    event.preventDefault();
    const kw = String(new FormData(form).get("keyword") ?? "").trim();
    lists.diagrams.page = 1;
    navigate(kw ? `recycle?${new URLSearchParams({ keyword: kw })}` : "recycle");
  }

  if (form.dataset.wsForm === "login") {
    event.preventDefault();
    clearFormErrors(form);
    const submitBtn = form.querySelector('button[type="submit"]');
    const hint = form.querySelector(".form-error");
    const fields = new FormData(form);
    const username = String(fields.get("username") ?? "").trim();
    const password = String(fields.get("password") ?? "");

    if (!username && !password) {
      setFieldError(form, [form.elements.username, form.elements.password], "请输入登录账号与密码。", { focus: true });
      return;
    }
    if (!username) {
      setFieldError(form, form.elements.username, "请输入登录账号。", { focus: true });
      return;
    }
    if (!password) {
      setFieldError(form, form.elements.password, "请输入登录密码。", { focus: true });
      return;
    }

    if (submitBtn) submitBtn.disabled = true;

    try {
      const res = await api.login(username, password);
      setAccessToken(res.accessToken);
      resetSessionState();
      account = res.user;
      accountFetchedAt = Date.now();
      lists.diagrams.page = 1;
      lists.collaborations.page = 1;
      navigate("mine");
    } catch (err) {
      if (err?.status === 401) {
        setFieldError(form, [form.elements.username, form.elements.password], err.message || "账号或密码不正确。");
      } else if (hint) {
        hint.textContent = err.message || "账号或密码不正确。";
        hint.hidden = false;
      }
    } finally {
      if (submitBtn) submitBtn.disabled = false;
    }
  }
});

app.addEventListener("change", (event) => {
  const field = event.target;
  if (field.dataset.wsChange === "sort") {
    const listName = field.closest("[data-ws-list]")?.dataset.wsList || "diagrams";
    const list = lists[listName] ?? lists.diagrams;
    list.sort = field.value;
    list.page = 1;
    refreshPartialList(listName);
    return;
  }
  if (field.form?.dataset.wsForm === "search" && (field.name === "start" || field.name === "end")) {
    const form = field.form;
    const startVal = form.elements.start?.value;
    const endVal = form.elements.end?.value;
    if (startVal && endVal && startVal > endVal) {
      setFieldError(form, form.elements.end, "结束日期不能早于起始日期。");
    } else {
      clearFormErrors(form);
    }
  }
});

app.addEventListener("input", (event) => {
  const form = event.target.form;
  if (form?.dataset.wsForm === "search" || form?.dataset.wsForm === "login") {
    clearFormErrors(form);
  }
});

app.addEventListener("focusout", (event) => {
  const field = event.target;
  const form = field?.form;
  if (form?.dataset.wsForm !== "login") return;
  if (event.relatedTarget?.closest?.("[data-password-toggle], button[type='submit']")) return;
  if (field.name === "username" && !String(field.value ?? "").trim()) {
    setFieldError(form, field, "请输入登录账号。");
  } else if (field.name === "password" && !String(field.value ?? "")) {
    setFieldError(form, field, "请输入登录密码。");
  }
});

function resetMenuPopover(details) {
  const popover = details.querySelector(":scope > .menu-popover");
  if (!popover || popover.classList.contains("menu-popover--up")) return;
  popover.classList.remove("is-positioned");
  popover.style.left = "";
  popover.style.top = "";
}

function positionMenuPopover(details) {
  const summary = details.querySelector(":scope > summary");
  const popover = details.querySelector(":scope > .menu-popover");
  if (!summary || !popover || popover.classList.contains("menu-popover--up")) return;

  popover.classList.remove("is-positioned");
  popover.style.left = "0px";
  popover.style.top = "0px";

  const triggerRect = summary.getBoundingClientRect();
  const popRect = popover.getBoundingClientRect();
  const margin = 12;

  const left = Math.max(
    margin,
    Math.min(window.innerWidth - popRect.width - margin, triggerRect.right - popRect.width),
  );
  const spaceBelow = window.innerHeight - triggerRect.bottom - margin;
  const top =
    spaceBelow >= popRect.height + 6 || triggerRect.top < popRect.height + 6
      ? Math.min(window.innerHeight - popRect.height - margin, triggerRect.bottom + 6)
      : Math.max(margin, triggerRect.top - popRect.height - 6);

  popover.style.left = `${Math.round(left)}px`;
  popover.style.top = `${Math.round(Math.max(margin, top))}px`;
  popover.classList.add("is-positioned");
}

function openMenu(details) {
  resetMenuPopover(details);
  details.open = true;
  positionMenuPopover(details);
}

function closeMenu(details) {
  details.open = false;
  resetMenuPopover(details);
}

function closeOpenMenus(except = null) {
  for (const opened of app.querySelectorAll(".menu[open]")) {
    if (opened !== except) {
      closeMenu(opened);
    }
  }
}

document.addEventListener(
  "toggle",
  (event) => {
    const details = event.target;
    if (!(details instanceof HTMLDetailsElement) || !details.classList.contains("menu")) return;
    if (details.open) {
      closeOpenMenus(details);
      const popover = details.querySelector(":scope > .menu-popover");
      if (popover && !popover.classList.contains("menu-popover--up") && !popover.classList.contains("is-positioned")) {
        positionMenuPopover(details);
      }
    } else {
      resetMenuPopover(details);
    }
  },
  true,
);

document.addEventListener(
  "click",
  (event) => {
    for (const opened of app.querySelectorAll(".menu[open]")) {
      if (!opened.contains(event.target)) {
        closeMenu(opened);
      }
    }
  },
  true,
);

document.addEventListener("keydown", (event) => {
  if (event.key !== "Escape") return;
  if (document.querySelector("dialog[open]")) return;
  const opened = app.querySelector(".menu[open]");
  if (!opened) return;
  const summary = opened.querySelector(":scope > summary");
  closeMenu(opened);
  summary?.focus();
});

window.addEventListener(
  "scroll",
  (event) => {
    if (event.target instanceof Element && event.target.closest(".menu-popover")) return;
    for (const opened of app.querySelectorAll(".menu[open]")) {
      if (!opened.classList.contains("side-account")) {
        closeMenu(opened);
      }
    }
  },
  true,
);

window.addEventListener("resize", () => {
  closeOpenMenus();
});

window.addEventListener("hashchange", () => {
  lists.diagrams.page = 1;
  lists.collaborations.page = 1;
  window.scrollTo(0, 0);
  render();
});

render();
